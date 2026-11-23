using UnityEditor;

namespace VFXHub
{
    public static class VfxSettings
    {
        public const string LibraryPathKey = "VFXHub.LibraryPath";

        public static string LibraryPath
        {
            get => EditorPrefs.GetString(LibraryPathKey, VfxLibrary.DefaultLibraryPath);
            set => EditorPrefs.SetString(LibraryPathKey, value);
        }
    }
}
