using UnityEditor;

namespace VFXHub
{
    public static class VfxSettings
    {
        public const string LibraryPathKey = "VFXHub.LibraryPath";
        public const string ShaderSourcePathKey = "VFXHub.ShaderSourcePath";

        public static string LibraryPath
        {
            get => EditorPrefs.GetString(LibraryPathKey, VfxLibrary.DefaultLibraryPath);
            set => EditorPrefs.SetString(LibraryPathKey, value);
        }

        public static string ShaderSourcePath
        {
            get => EditorPrefs.GetString(ShaderSourcePathKey, VfxLibrary.DefaultShaderSourcePath);
            set => EditorPrefs.SetString(ShaderSourcePathKey, value);
        }
    }
}
