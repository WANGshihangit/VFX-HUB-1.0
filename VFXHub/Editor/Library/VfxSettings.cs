using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class VfxSettings
    {
        private const string LegacyLibraryPathKey = "VFXHub.LibraryPath";
        public const string ShaderSourcePathKey = "VFXHub.ShaderSourcePath";
        public const string DefaultTargetFolder = "Assets/VFXHubImported";

        private static readonly string ProjectScope = GetProjectScope(Application.dataPath);

        public static string LibraryPathKey => LegacyLibraryPathKey + "." + ProjectScope;
        internal static string TargetFolderKey => "VFXHub.TargetFolder." + ProjectScope;

        internal static string WorkerRoot;
        public static string LibraryPath
        {
            get => WorkerRoot ?? (EditorPrefs.HasKey(LibraryPathKey)
                ? EditorPrefs.GetString(LibraryPathKey)
                : EditorPrefs.GetString(LegacyLibraryPathKey, VfxLibrary.DefaultLibraryPath));
            set => EditorPrefs.SetString(LibraryPathKey, value);
        }

        public static string TargetFolder
        {
            get => EditorPrefs.GetString(TargetFolderKey, DefaultTargetFolder);
            set => EditorPrefs.SetString(TargetFolderKey, value);
        }

        public static string ShaderSourcePath
        {
            get => EditorPrefs.GetString(ShaderSourcePathKey, VfxLibrary.DefaultShaderSourcePath);
            set => EditorPrefs.SetString(ShaderSourcePathKey, value);
        }

        private static string GetProjectScope(string dataPath)
        {
            var project = Path.GetFullPath(Path.Combine(dataPath, ".."));
            if (Path.DirectorySeparatorChar == '\\') project = project.ToUpperInvariant();
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(project))).Replace("-", "");
        }
    }
}
