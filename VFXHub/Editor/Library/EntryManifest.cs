using System;
using System.Collections.Generic;

namespace VFXHub
{
    [Serializable]
    public class EntryFileRecord
    {
        public string relPath;
        public string guid;
        public string assetType;
        public string displayName = "";
        public string previewFile = "";
        public string category = "";
    }

    [Serializable]
    public class EntryExternalRef
    {
        public string guid;
        public string sourcePath;
        public string package;
    }

    [Serializable]
    public class EntryManifest
    {
        public string id;
        public string name;
        public string category = "uncategorized";
        public List<string> tags = new List<string>();
        public string archivePath = "";
        public string archiveHash = "";
        public string sourcePackage = "";
        public string savedWithUnity = "";
        public string savedAt = "";
        public int revision = 1;
        public List<string> pipeline = new List<string>();
        public string thumbnail = "";
        public List<string> rootAssets = new List<string>();
        public List<EntryFileRecord> files = new List<EntryFileRecord>();
        public List<EntryExternalRef> externalRefs = new List<EntryExternalRef>();
    }

    [Serializable]
    public class IndexEntry
    {
        public string id;
        public string name;
        public string category;
        public string folder;
        public string addedAt;
        public string updatedAt;
    }

    [Serializable]
    public class LibraryIndex
    {
        public int version = 1;
        public List<IndexEntry> entries = new List<IndexEntry>();
        public List<string> categories = new List<string>();
        public List<string> textureCategories = new List<string>();
    }
}
