// Copyright Epic Games, Inc. All Rights Reserved.
// Use of this file is governed by the Unreal Engine End User License Agreement in LICENSE.txt (https://www.unrealengine.com/eula), unless a custom license from Epic governs your use.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AutomationTool;
using EpicGames.Core;
using Microsoft.Extensions.Logging;
using UnrealBuildBase;
using UnrealBuildTool;

using static AutomationTool.CommandUtils;

/// <summary>
/// Makes the bootstrap executable of a packaged game on a host which cannot edit the resources of a Windows executable. ModuleResourceUpdate does that
/// with functions which are part of Windows, so here BootstrapPackagedGame is linked for each game with the same resources instead.
/// </summary>
static class BootstrapLinker
{
	const string TargetName = "BootstrapPackagedGame";

	/// <summary>
	/// Links the bootstrap executable for a project. UnrealBuildTool gives it the project's icon and version information.
	/// </summary>
	/// <param name="ProjectFile">The project being packaged</param>
	/// <param name="Resources">The strings which BootstrapPackagedGame.cpp reads, by resource ID</param>
	/// <param name="OutputFile">Where to write the executable</param>
	public static void Link(FileReference ProjectFile, IReadOnlyDictionary<int, string> Resources, FileReference OutputFile)
	{
		string ScriptText = GetResourceScript(Resources);

		// The linker runs in Engine/Source. A relative path has no spaces to quote, and naming the file after its contents makes a change relink the executable.
		string ResourceName = $"{TargetName}-{ContentHash.MD5(ScriptText)}";
		DirectoryReference ResourceDir = DirectoryReference.Combine(Unreal.EngineDirectory, "Intermediate", TargetName);
		DirectoryReference.CreateDirectory(ResourceDir);
		FileReference.WriteAllText(FileReference.Combine(ResourceDir, $"{ResourceName}.rc"), ScriptText);
		RunAndLog(CmdEnv, GetResourceCompiler().FullName, $"/no-preprocess /fo \"{ResourceDir}/{ResourceName}.res\" -- \"{ResourceDir}/{ResourceName}.rc\"", LogName: "llvm-rc");

		// UnrealBuildTool writes the executable to the project's directory, or to the engine's if the project is part of the engine
		FileReference[] BuiltFiles = [.. new[] { ProjectFile.Directory, Unreal.EngineDirectory }
			.Select(x => FileReference.Combine(x, "Binaries", "Win64", $"{TargetName}-Win64-Shipping.exe"))];
		if (FileReference.Exists(BuiltFiles[0])) // the directory does not exist either in a project without code
		{
			FileReference.Delete(BuiltFiles[0]);
		}
		RunUBT(CmdEnv, UnrealBuild.UnrealBuildToolDll, ProjectFile, TargetName, UnrealTargetPlatform.Win64, UnrealTargetConfiguration.Shipping,
			$"-LinkerArguments=../Intermediate/{TargetName}/{ResourceName}.res");
		FileReference BuiltFile = BuiltFiles.FirstOrDefault(FileReference.Exists)
			?? throw new AutomationException("UnrealBuildTool did not write {0}", BuiltFiles[0]);

		DirectoryReference.CreateDirectory(OutputFile.Directory);
		FileReference.Copy(BuiltFile, OutputFile, true);
		Logger.LogInformation("Linked bootstrap executable; {File}", OutputFile);
	}

	/// <summary>
	/// Gets a resource script with null terminated UTF-16 strings, written as numbers so that no character needs escaping
	/// </summary>
	static string GetResourceScript(IReadOnlyDictionary<int, string> Resources)
	{
		StringBuilder Script = new("LANGUAGE 9, 1\n"); // en-us, like ModuleResourceUpdate
		foreach ((int ResourceId, string Value) in Resources.OrderBy(x => x.Key))
		{
			Script.Append($"{ResourceId} RCDATA {{ {String.Join(", ", (Value + "\0").Select(x => (int)x))} }}\n");
		}
		return Script.ToString();
	}

	/// <summary>
	/// Finds the resource compiler which Windows builds use on this host. Any version will do.
	/// </summary>
	static FileReference GetResourceCompiler()
	{
		DirectoryReference ClangDir = DirectoryReference.Combine(Unreal.EngineDirectory, "Binaries", "Linux", "EpicClang");
		IEnumerable<DirectoryReference> VersionDirs = DirectoryReference.Exists(ClangDir) ? DirectoryReference.EnumerateDirectories(ClangDir) : [];
		return VersionDirs.Select(x => FileReference.Combine(x, "bin", "x64", "llvm-rc")).FirstOrDefault(FileReference.Exists)
			?? throw new AutomationException("Unable to find llvm-rc in {0}. To set it up, run \"{1}\".", ClangDir, FileReference.Combine(Unreal.RootDirectory, "SetupWin64.sh"));
	}
}
