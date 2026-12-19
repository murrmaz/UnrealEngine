// Copyright Epic Games, Inc. All Rights Reserved.
// Use of this file is governed by the Unreal Engine End User License Agreement in LICENSE.txt (https://www.unrealengine.com/eula), unless a custom license from Epic governs your use.

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using EpicGames.Core;
using UnrealBuildBase;

namespace UnrealBuildTool
{
	/// <summary>
	/// The parts of a Visual C++ environment which differ on a host that builds Windows targets with a cross compiler
	/// </summary>
	partial class VCEnvironment
	{
		/// <summary>
		/// Combines a directory with relative path components, matching the case of directories which already exist. A cross compiling host may
		/// have a case-sensitive file system, and the Windows SDK and MSVC directory names differ in case between their own installers and tools
		/// which prepare them for other hosts. Other hosts get the same result as DirectoryReference.Combine.
		/// </summary>
		/// <param name="baseDir">The base directory</param>
		/// <param name="components">Relative path components</param>
		/// <returns>The combined directory</returns>
		public static DirectoryReference CombineIgnoringCase(DirectoryReference baseDir, params string[] components)
		{
			if (!MicrosoftPlatformSDK.IsCrossCompiling)
			{
				return DirectoryReference.Combine(baseDir, components);
			}

			DirectoryReference result = baseDir;
			foreach (string component in components)
			{
				DirectoryReference exactDir = DirectoryReference.Combine(result, component);
				result = DirectoryReference.Exists(exactDir) || !DirectoryReference.Exists(result)
					? exactDir
					: DirectoryReference.EnumerateDirectories(result).FirstOrDefault(x => x.GetDirectoryName().Equals(component, StringComparison.OrdinalIgnoreCase)) ?? exactDir;
			}
			return result;
		}

		/// <summary>
		/// Gets the path to the library linker on a cross compiling host
		/// </summary>
		static FileReference GetCrossCompileLibraryLinkerToolPath()
		{
			string hostBinariesDir = MicrosoftPlatformSDK.MSVCHostUnrealArch.bIsX64 ? "Linux" : "LinuxArm64";
			return FileReference.Combine(Unreal.EngineDirectory, "Binaries", hostBinariesDir, "UnrealBuildAccelerator", "UbaObjTool");
		}

		/// <summary>
		/// Gets the path to the LLVM resource compiler, for hosts which cannot run the one in the Windows SDK.
		/// It is part of the LLVM toolchain, so it is expected next to the compiler.
		/// </summary>
		/// <param name="compilerBinDir">Directory containing the compiler</param>
		private static FileReference GetLLVMResourceCompilerToolPath(DirectoryReference compilerBinDir)
		{
			FileReference toolPath = FileReference.Combine(compilerBinDir, $"llvm-rc{BuildHostPlatform.Current.BinarySuffix}");
			if (!FileReference.Exists(toolPath))
			{
				throw new BuildException("Unable to find {0}, which is required to compile Windows resources on this host. To set it up, run \"{1}\".", toolPath, MicrosoftPlatformSDK.CrossCompileSetupScript);
			}
			return toolPath;
		}

		/// <summary>
		/// Overlay files already written by this process, by the directories they cover. The Lazy makes concurrent callers wait for the file.
		/// </summary>
		static readonly ConcurrentDictionary<string, Lazy<FileReference>> s_caseInsensitiveOverlayFiles = new();

		/// <summary>
		/// Gets an overlay which makes looking up files under a set of directories ignore case, writing it if this process has not already
		/// </summary>
		/// <param name="directories">Root directories to cover</param>
		/// <returns>The overlay file</returns>
		static FileReference GetCaseInsensitiveOverlayFile(IReadOnlyList<DirectoryReference> directories)
		{
			return s_caseInsensitiveOverlayFiles.GetOrAdd(String.Join(';', directories), _ => new(() => WriteCaseInsensitiveOverlayFile(directories))).Value;
		}

		/// <summary>
		/// Writes an LLVM virtual file system overlay which maps the files under a set of directories to themselves, ignoring case
		/// </summary>
		/// <param name="directories">Root directories to cover</param>
		/// <returns>The overlay file</returns>
		static FileReference WriteCaseInsensitiveOverlayFile(IEnumerable<DirectoryReference> directories)
		{
			static string Quote(string text) => JsonSerializer.Serialize(text);

			StringBuilder contents = new();
			contents.AppendLine("{ \"version\": 0, \"case-sensitive\": \"false\", \"roots\": [");
			foreach (DirectoryReference rootDir in directories.Distinct().Where(DirectoryReference.Exists))
			{
				IEnumerable<IGrouping<DirectoryReference, FileReference>> filesByDirectory = DirectoryReference.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories)
					.GroupBy(x => x.Directory)
					.OrderBy(x => x.Key.FullName, StringComparer.Ordinal);
				foreach (IGrouping<DirectoryReference, FileReference> directory in filesByDirectory)
				{
					contents.AppendLine($"{{ \"name\": {Quote(directory.Key.FullName)}, \"type\": \"directory\", \"contents\": [");

					// An SDK prepared for a case-sensitive file system may hold the same name in more than one case
					IEnumerable<FileReference> files = directory.OrderBy(x => x.FullName, StringComparer.Ordinal).DistinctBy(x => x.GetFileName(), StringComparer.OrdinalIgnoreCase);
					foreach (FileReference file in files)
					{
						contents.AppendLine($"{{ \"name\": {Quote(file.GetFileName())}, \"type\": \"file\", \"external-contents\": {Quote(file.FullName)} }},");
					}
					contents.AppendLine("] },");
				}
			}
			contents.AppendLine("] }");

			string text = contents.ToString();
			FileReference overlayFile = FileReference.Combine(Unreal.EngineDirectory, "Intermediate", "Build", "Win64", $"WindowsSdkOverlay-{ContentHash.MD5(text)}.yaml");
			DirectoryReference.CreateDirectory(overlayFile.Directory);
			Utils.WriteFileIfChanged(overlayFile, text, Log.Logger);
			return overlayFile;
		}
	}
}
