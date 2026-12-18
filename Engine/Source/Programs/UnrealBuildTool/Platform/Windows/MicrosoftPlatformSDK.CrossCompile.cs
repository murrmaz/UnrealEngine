// Copyright Epic Games, Inc. All Rights Reserved.
// Use of this file is governed by the Unreal Engine End User License Agreement in LICENSE.txt (https://www.unrealengine.com/eula), unless a custom license from Epic governs your use.

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using EpicGames.Core;
using UnrealBuildBase;

namespace UnrealBuildTool
{
	/// <summary>
	/// Finding the toolchain on a host which builds Windows targets with a cross compiler
	/// </summary>
	internal partial class MicrosoftPlatformSDK : UEBuildPlatformSDK
	{
		/// <summary>
		/// Whether this host builds Windows targets with a cross compiler. Such a host cannot run the MSVC or Windows SDK tools, so it takes the headers
		/// and libraries from AutoSDK or the in-tree SDK directory (HostLinux/Win64, with the same layout as HostWin64/Win64) and every tool from Clang.
		/// </summary>
		public static bool IsCrossCompiling => OperatingSystem.IsLinux();

		/// <summary>
		/// The in-tree directory for SDKs which this host uses, beside the bundled Linux toolchain
		/// </summary>
		static DirectoryReference InTreeHostSdkDir => DirectoryReference.Combine(Unreal.EngineDirectory, "Extras", "ThirdPartyNotUE", "SDKs", $"Host{BuildHostPlatform.Current.Platform}");

		/// <summary>
		/// Gets the directory whose Win64 subdirectory holds the Windows SDK and MSVC. This is the AutoSDK directory, except that a cross compiling
		/// host uses the in-tree SDK directory if AutoSDK is not set up or has nothing for Win64.
		/// </summary>
		/// <param name="hostSdkDir">Receives the directory</param>
		/// <returns>True if there is a directory to search</returns>
		static bool TryGetHostSdkDir([NotNullWhen(true)] out DirectoryReference? hostSdkDir)
		{
			bool hasAutoSdkDir = TryGetHostPlatformAutoSDKDir(out hostSdkDir);
			if (!IsCrossCompiling || (hasAutoSdkDir && DirectoryReference.Exists(DirectoryReference.Combine(hostSdkDir!, "Win64"))))
			{
				return hasAutoSdkDir;
			}

			hostSdkDir = InTreeHostSdkDir;
			return DirectoryReference.Exists(DirectoryReference.Combine(hostSdkDir, "Win64"));
		}

		/// <inheritdoc/>
		public override string? GetMissingSDKHelp() => IsCrossCompiling ? GetCrossCompileSdkHelp(UnrealArch.X64) : null;

		/// <summary>
		/// Explains how to install the Windows SDK and MSVC files on a cross compiling host
		/// </summary>
		/// <param name="architecture">The target architecture</param>
		/// <returns>Instructions for the user</returns>
		public static string GetCrossCompileSdkHelp(UnrealArch architecture)
		{
			// The versions come from Windows_SDK.json. xwin names the MSVC version as the Visual Studio component does, and the SDK version without its last part.
			string sdkVersion = SDK.GetMainVersion();
			string xwinSdkVersion = String.Join('.', sdkVersion.Split('.').Take(3));
			string xwinMsvcVersion = s_visualStudio2026SuggestedComponents
				.Select(x => Regex.Match(x, @"\.VC\.(\d+\.\d+\.\d+\.\d+)\.x86\.x64$"))
				.Where(x => x.Success)
				.Select(x => $" --crt-version {x.Groups[1].Value}")
				.FirstOrDefault("");
			string xwinArch = architecture.bIsX64 ? "" : " --arch x86_64,aarch64";
			return String.Join(Environment.NewLine,
				$"Building for Windows on {BuildHostPlatform.Current.Platform} needs the Windows SDK ({sdkVersion}) and the MSVC headers and libraries ({MinimumVisualCppVersion} or later).",
				"They are Microsoft software and are not included with the Unreal Engine. You can download them with the xwin utility (https://github.com/Jake-Shadle/xwin):",
				"",
				$"  xwin --manifest-version 18{xwinMsvcVersion} --sdk-version {xwinSdkVersion}{xwinArch} --include-atl --include-debug-runtime splat --use-winsysroot-style --preserve-ms-arch-notation --include-debug-libs --disable-symlinks --output \"{DirectoryReference.Combine(InTreeHostSdkDir, "Win64")}\"");
		}

		/// <summary>
		/// Gets the version of a Clang compiler which this host can run, from its --version output
		/// </summary>
		/// <param name="compilerFile">The compiler executable</param>
		/// <returns>Version of the compiler, or 0.0.0 if it could not be determined</returns>
		static VersionNumber GetCrossCompileClangVersion(FileReference compilerFile)
		{
			string output = Utils.RunLocalProcessAndReturnStdOut(compilerFile.FullName, "--version", null);
			Match match = Regex.Match(output, @"clang version (\d+)\.(\d+)\.(\d+)");
			return match.Success
				? new(Int32.Parse(match.Groups[1].Value), Int32.Parse(match.Groups[2].Value), Int32.Parse(match.Groups[3].Value))
				: new(0, 0, 0);
		}

		/// <summary>
		/// Determines if an ELF executable is for the given machine type
		/// </summary>
		/// <param name="file">The executable</param>
		/// <param name="machineType">PE machine type: 0x8664 for x64, otherwise Arm64</param>
		/// <returns>True if the executable is for that machine type</returns>
		static bool IsElfExecutableMachineType(FileReference file, ushort machineType)
		{
			// The machine type of an ELF executable is the 16 bit value at offset 18
			using FileStream elfStream = new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
			byte[] elfHeader = new byte[20];
			if (elfStream.Read(elfHeader, 0, elfHeader.Length) != elfHeader.Length || BinaryPrimitives.ReadUInt32BigEndian(elfHeader.AsSpan()) != 0x7f454c46)
			{
				return false;
			}

			const ushort EM_X86_64 = 62;
			const ushort EM_AARCH64 = 183;
			ushort elfMachine = BinaryPrimitives.ReadUInt16LittleEndian(elfHeader.AsSpan(18));
			return elfMachine == (machineType == 0x8664 ? EM_X86_64 : EM_AARCH64);
		}

		/// <summary>
		/// Determines if a directory contains a usable MSVC toolchain. Only its headers and libraries are used, which work on any host,
		/// and there is no compiler to read the version from, so the version comes from crtversion.h. The directory name is not always the version: xwin uses the package version.
		/// </summary>
		/// <param name="toolChainDir">The toolchain directory</param>
		/// <param name="hostArchitecture">The host architecture</param>
		/// <param name="version">Receives the toolchain version</param>
		/// <returns>True if the directory contains a usable toolchain</returns>
		static bool IsValidCrossCompileToolChainDirMSVC(DirectoryReference toolChainDir, UnrealArch hostArchitecture, [NotNullWhen(true)] out VersionNumber? version)
		{
			version = null;
			FileReference versionFile = FileReference.Combine(VCEnvironment.CombineIgnoringCase(toolChainDir, "include"), "crtversion.h");
			if (hostArchitecture != MSVCHostUnrealArch || !FileReference.Exists(versionFile))
			{
				return false;
			}

			string contents = FileReference.ReadAllText(versionFile);
			int[] components = [.. new[] { "MAJOR", "MINOR", "BUILD" }
				.Select(x => Regex.Match(contents, $@"#define\s+_VC_CRT_{x}_VERSION\s+(\d+)"))
				.Where(x => x.Success)
				.Select(x => Int32.Parse(x.Groups[1].Value))];
			if (components.Length != 3)
			{
				return false;
			}

			version = new(components);
			return true;
		}

		/// <summary>
		/// Determines if an MSVC toolchain has the libraries for a target architecture
		/// </summary>
		/// <param name="toolChainDir">The toolchain directory</param>
		/// <param name="targetArchitecture">The target architecture</param>
		/// <returns>True if the libraries are present</returns>
		static bool HasCrossCompileToolChainLibraries(DirectoryReference toolChainDir, UnrealArch targetArchitecture)
		{
			return DirectoryReference.Exists(VCEnvironment.CombineIgnoringCase(toolChainDir, "lib", targetArchitecture.WindowsSystemLibDir));
		}
	}
}
