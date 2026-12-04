using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;

namespace vietlabs.fr2
{
    internal partial class FR2_Asset
    {
        // ----------------------- FILE INFO ------------------------

        public bool fileInfoDirty => type == AssetType.UNKNOWN || m_fileInfoReadTS < m_assetChangeTS;
        public bool fileContentDirty => (m_fileWriteTS != m_cachefileWriteTS) && !isBuiltIn;
        public bool isDirty => (fileInfoDirty || fileContentDirty) && !isBuiltIn;
        public bool isBuiltIn => type == AssetType.BUILT_IN;
        public bool hasBeenScanned => m_cachefileWriteTS > 0 || isBuiltIn;

        internal string fileInfoHash => IsCriticalAsset() ? LoadFileInfo().m_fileInfoHash : (m_fileSize > 0 ? m_fileSize + extension : null);
        // Assets FR2 does not parse get their size from FR2_FileSizeStore, never from a blocking read.
        internal long fileSize => IsCriticalAsset() ? LoadFileInfo().m_fileSize : m_fileSize;

        internal bool hasFileSize => m_fileSize > 0;

        internal void SetStoredFileSize(long size)
        {
            if (m_fileSize == size) return;
            m_fileSize = size;
            InvalidateDrawCache();
        }
        public string AtlasName => LoadFileInfo().m_atlas;
        public string AssetBundleName => LoadFileInfo().m_assetbundle;
        public string AddressableName => LoadFileInfo().m_addressable;

        internal void SetAddressableName(string address)
        {
            if (m_addressable == address) return;
            m_addressable = address;
            InvalidateDrawCache();
        }

        private bool ExistOnDisk()
        {
            if (isBuiltIn) return true;
            if (IsMissing) return false; // asset not exist - no need to check FileSystem!
            if (type == AssetType.FOLDER || type == AssetType.UNKNOWN)
            {
                if (Directory.Exists(m_assetPath))
                {
                    if (type == AssetType.UNKNOWN) type = AssetType.FOLDER;
                    return true;
                }

                if (type == AssetType.FOLDER) return false;
            }

            // must be file here
            if (!File.Exists(m_assetPath)) return false;

            if (type == AssetType.UNKNOWN) GuessAssetType();
            return true;
        }

        internal FR2_Asset LoadFileInfo()
        {
            // Assets FR2 does not parse are never marked dirty, so their info (bundle, atlas, address) is read on first use.
            if (!fileInfoDirty && m_fileInfoReadTS != 0) return this;
            LoadPathInfo(); // a moved asset keeps its old path until this reload

            // Invalidate draw cache when file info changes
            InvalidateDrawCache();
            
            m_fileInfoReadTS = FR2_Unity.Epoch(DateTime.Now);
            if (isBuiltIn) return this;
            if (IsMissing) return this;

            if (!ExistOnDisk())
            {
                state = AssetState.MISSING;
                return this;
            }

            if (type == AssetType.FOLDER) return this; // nothing to read

            Type assetType = AssetDatabase.GetMainAssetTypeAtPath(m_assetPath);
            if (assetType == typeof(FR2_Cache)) return this;

            var info = new FileInfo(m_assetPath);
            m_fileSize = info.Length;
            m_fileInfoHash = info.Length + info.Extension;
            m_addressable = FR2_Addressable.GetAddress(guid);
            m_addressableGroup = FR2_Addressable.GetBundleGroup(guid);
            m_assetbundle = AssetDatabase.GetImplicitAssetBundleName(m_assetPath);

            if (assetType == typeof(Texture2D))
            {
                AssetImporter importer = AssetImporter.GetAtPath(m_assetPath);
                if (importer is TextureImporter tImporter)
                {
                    #pragma warning disable CS0618
                    if (tImporter.qualifiesForSpritePacking) m_atlas = tImporter.spritePackingTag;
                    #pragma warning restore CS0618
                }
            }

            // check if file content changed
            var metaInfo = new FileInfo(m_assetPath + ".meta");
            int assetTime = FR2_Unity.Epoch(info.LastWriteTime);
            int metaTime = FR2_Unity.Epoch(metaInfo.LastWriteTime);

            // update fileChangeTimeStamp
            m_fileWriteTS = Mathf.Max(metaTime, assetTime);
            
            // Invalidate cache when file timestamps change
            InvalidateDrawCache();
            return this;
        }

        // Cheap stat of asset + .meta against the timestamp recorded when the content was last read.
        internal bool ContentChangedOnDisk()
        {
            if (isBuiltIn || IsMissing || type == AssetType.FOLDER) return false;
            if (!hasBeenScanned) return true;

            var info = new FileInfo(m_assetPath);
            if (!info.Exists) return false;

            var metaInfo = new FileInfo(m_assetPath + ".meta");
            int assetTime = FR2_Unity.Epoch(info.LastWriteTime);
            int metaTime = FR2_Unity.Epoch(metaInfo.LastWriteTime);
            return Mathf.Max(metaTime, assetTime) != m_cachefileWriteTS;
        }

        internal void GuessAssetType()
        {
            var ext = extension;
            if (SCRIPT_EXTENSIONS.Contains(ext))
            {
                type = AssetType.SCRIPT;
                return;
            }
            
            if (REFERENCABLE_EXTENSIONS.Contains(ext))
            {
                bool isUnity = string.Equals(ext, ".unity", StringComparison.OrdinalIgnoreCase);
                type = isUnity ? AssetType.SCENE : AssetType.REFERENCABLE;

                if (string.Equals(ext, ".asset", StringComparison.OrdinalIgnoreCase) || isUnity || 
                    string.Equals(ext, ".spriteatlas", StringComparison.OrdinalIgnoreCase))
                {
                    if (!IsYamlFile(m_assetPath)) type = AssetType.BINARY_ASSET;
                }
                return;
            }
            
            if (REFERENCABLE_JSON.Contains(ext) || UI_TOOLKIT.Contains(ext))
            {
                type = AssetType.REFERENCABLE;
                return;
            }
            
            if (REFERENCABLE_META.Contains(ext))
            {
                type = AssetType.REFERENCABLE;
                return;
            }
            
            if (string.Equals(ext, ".fbx", StringComparison.OrdinalIgnoreCase))
            {
                type = AssetType.MODEL;
                return;
            }
            
            if (string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase))
            {
                type = AssetType.DLL;
                return;
            }
            
            type = AssetType.NON_READABLE;
        }
        
        private static readonly byte[] YamlHeader = { (byte)'%', (byte)'Y', (byte)'A', (byte)'M', (byte)'L' };
        
        private bool IsYamlFile(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var buffer = new byte[5];
                    if (stream.Read(buffer, 0, 5) < 5) return false;
                    
                    for (int i = 0; i < 5; i++)
                    {
                        if (buffer[i] != YamlHeader[i]) return false;
                    }
                    return true;
                }
            }
            catch
            {
                state = AssetState.MISSING;
                return false;
            }
        }


        internal void MarkAsMoved()
        {
            m_pathLoaded = false; // Reload assetPath
            m_fileInfoReadTS = 0; // Reload FileInfo
            m_assetChangeTS = FR2_Unity.Epoch(DateTime.Now);
            state = AssetState.CACHE;
        }

        internal void MarkAsDeleted()
        {
            state = AssetState.MISSING;
            m_assetChangeTS = FR2_Unity.Epoch(DateTime.Now);
        }
        
        internal void MarkAsDirty() // all dirty for now?
        {
            state = AssetState.NEW;
            
            // Dirty everything?
            m_fileInfoReadTS = 0; // Reload FileInfo
            m_assetChangeTS = FR2_Unity.Epoch(DateTime.Now);
            m_cachefileWriteTS = 0; // Reload 
        }
    }
} 