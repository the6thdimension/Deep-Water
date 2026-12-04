using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{

    [Serializable]
    internal partial class FR2_Asset
    {

        // Constants moved to FR2_Asset.Constants.cs

        // ----------------------------- DRAW  ---------------------------------------

        [SerializeField] public string guid;

        // Need to read FileInfo: soft-cache (always re-read when needed)
        [SerializeField] public AssetType type;
        [SerializeField] private string m_fileInfoHash;
        [SerializeField] private string m_assetbundle;
        [SerializeField] private string m_addressable;

        [NonSerialized] private string m_addressableGroup;

        [SerializeField] private string m_atlas;
        [SerializeField] private long m_fileSize;

        [SerializeField] private int m_assetChangeTS; // Realtime when asset changed (trigger by import asset operation)
        [SerializeField] private int m_fileInfoReadTS; // Realtime when asset being read

        [SerializeField] private int m_fileWriteTS; // file's lastModification (file content + meta)
        [SerializeField] private int m_cachefileWriteTS; // file's lastModification at the time the content being read
        [SerializeField] private bool m_forceIncludeInBuild;

        [NonSerialized] internal int refreshStamp;
        [SerializeField] internal List<Classes> UseGUIDsList = new List<Classes>();

        private bool _isExcluded;
        private Dictionary<string, HashSet<long>> _UseGUIDs;
        private float excludeTS;


        // ----------------------------- DRAW  ---------------------------------------
        internal HashSet<long> HashUsedByClassesIds = new HashSet<long>();
        // Path info moved to FR2_Asset.PathInfo.cs


        // Do not cache
        [NonSerialized] internal AssetState state;
        [NonSerialized] private Dictionary<string, FR2_Asset> _usedByMap;// = new Dictionary<string, FR2_Asset>();
        
        
        public Dictionary<string, FR2_Asset> UsedByMap
        {
            get
            {
                return _usedByMap ??= new Dictionary<string, FR2_Asset>();
            }
        }
        
        // Internal method for ClearUsedBy to clear without creating new dictionary
        internal void ClearUsedByInternal()
        {
            if (_usedByMap != null && _usedByMap.Count > 0 && type == AssetType.SCENE)
            {
                FR2_LOG.LogWarning($"[ClearUsedByInternal] Clearing scene {assetPath} with {_usedByMap.Count} references!");
            }
            _usedByMap?.Clear();
        }

        public FR2_Asset(string guid)
        {
            this.guid = guid;
            type = BUILT_IN_ASSETS.Contains(guid) ? AssetType.BUILT_IN : AssetType.UNKNOWN;
        }

        public bool forcedIncludedInBuild => m_forceIncludeInBuild;

        // ----------------------- TYPE INFO ------------------------

        internal bool IsFolder => type == AssetType.FOLDER;
        internal bool IsScript => type == AssetType.SCRIPT;
        internal bool IsMissing => (state == AssetState.MISSING) && !isBuiltIn;

        internal bool IsReferencable => type == AssetType.REFERENCABLE ||
            type == AssetType.SCENE;

        internal bool IsBinaryAsset => type == AssetType.BINARY_ASSET ||
            type == AssetType.MODEL ||
            type == AssetType.TERRAIN ||
            type == AssetType.LIGHTING_DATA;
        // ------------------------------- GETTERS -----------------------------

        internal bool IsCriticalAsset()
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            if (type == AssetType.UNKNOWN) GuessAssetType();
            
            switch (type)
            {
                case AssetType.REFERENCABLE:
                case AssetType.SCENE:
                case AssetType.BINARY_ASSET:
                case AssetType.MODEL:
                case AssetType.TERRAIN:
                case AssetType.LIGHTING_DATA:
                    return true;

                // Only the .meta of a script can reference assets (MonoImporter default references)
                case AssetType.SCRIPT:
                    return extension == ".cs" && assetPath.StartsWith("Assets/", StringComparison.Ordinal);

                case AssetType.FOLDER:
                case AssetType.DLL:
                case AssetType.NON_READABLE:
                    return false;
            }

            if (string.IsNullOrEmpty(extension)) return false;
            return !NON_REFERENCE_EXTENSIONS.Contains(extension);
        }

        // GUID management methods moved to FR2_Asset.GuidManager.cs

        public override string ToString()
        {
            return $"FR2_Asset[{m_assetName}]";
        }

        // AddUseGUID methods moved to FR2_Asset.GuidManager.cs

        // ----------------------------- STATIC  ---------------------------------------

        internal static int SortByExtension(FR2_Asset a1, FR2_Asset a2)
        {
            if (a1 == null) return -1;
            if (a2 == null) return 1;

            int result = string.Compare(a1.m_extension, a2.m_extension, StringComparison.Ordinal);
            return result == 0 ? string.Compare(a1.m_assetName, a2.m_assetName, StringComparison.Ordinal) : result;
        }

        internal static List<FR2_Asset> FindUsage(FR2_Asset asset)
        {
            if (asset == null) return null;

            List<FR2_Asset> refs = FR2_Cache._inst.FindAssets(asset.UseGUIDs.Keys.ToArray(), true);


            return refs;
        }

        internal static List<FR2_Asset> FindUsedBy(FR2_Asset asset)
        {
            return asset._usedByMap.Values.ToList();
        }
        
        // ----------------------------- REPLACE GUIDS ---------------------------------------

        internal bool ReplaceReference(string fromGUID, string toGUID, TerrainData terrain = null)
        {
            if (IsMissing) return false;

            if (IsReferencable)
            {
                if (!File.Exists(m_assetPath))
                {
                    state = AssetState.MISSING;
                    return false;
                }

                try
                {
                    string text = File.ReadAllText(m_assetPath).Replace("\r", "\n");
                    File.WriteAllText(m_assetPath, text.Replace(fromGUID, toGUID));
                    return true;
                } catch (Exception e)
                {
                    state = AssetState.MISSING;
                    FR2_LOG.LogWarning("Replace Reference error :: " + e + "\n" + m_assetPath);
                }

                return false;
            }

            if (type == AssetType.TERRAIN)
            {
                var fromObj = FR2_Unity.LoadAssetWithGUID<UnityObject>(fromGUID);
                var toObj = FR2_Unity.LoadAssetWithGUID<UnityObject>(toGUID);
                var found = 0;

                if (fromObj is Texture2D tex)
                {
                    DetailPrototype[] arr = terrain.detailPrototypes;
                    for (var i = 0; i < arr.Length; i++)
                    {
                        if (arr[i].prototypeTexture != tex) continue;
                        found++;
                        arr[i].prototypeTexture = (Texture2D)toObj;
                    }

                    terrain.detailPrototypes = arr;
                    FR2_Terrain.ReplaceTerrainTextureDatas(terrain, tex, (Texture2D)toObj);
                }

                if (fromObj is GameObject go)
                {
                    TreePrototype[] arr2 = terrain.treePrototypes;
                    for (var i = 0; i < arr2.Length; i++)
                    {
                        if (arr2[i].prefab != go) continue;
                        found++;
                        arr2[i].prefab = (GameObject)toObj;
                    }

                    terrain.treePrototypes = arr2;
                }

                return found > 0;
            }

            FR2_LOG.LogWarning("Something wrong, should never be here - Ignored <" + m_assetPath + "> : not a readable type, can not replace ! " + type);
            return false;
        }

        // A reference to a sprite the target texture does not have is kept as it is, pointing at the old texture.
        private bool TargetHasFileId(string line, HashSet<long> targetFileIds)
        {
            if (targetFileIds == null) return true;

            const string FileID = "fileID: ";
            int startIndex = line.IndexOf(FileID, StringComparison.Ordinal) + FileID.Length;
            int endIndex = line.IndexOf(',', startIndex);
            if (endIndex < startIndex || !long.TryParse(line.Substring(startIndex, endIndex - startIndex), out long fileId)) return true;
            if (targetFileIds.Contains(fileId)) return true;

            FR2_LOG.LogWarning($"[Merge] Target texture has no sprite with fileID {fileId}, reference kept in {assetPath}");
            return false;
        }

        internal string ReplaceFileIdIfNeeded(string line, long toFileId)
        {
            const string FileID = "fileID: ";
            int index = line.IndexOf(FileID, StringComparison.Ordinal);
            if (index < 0 || toFileId <= 0) return line;
            int startIndex = index + FileID.Length;
            int endIndex = line.IndexOf(',', startIndex);
            if (endIndex > startIndex)
            {
                string fromFileId = line.Substring(startIndex, endIndex - startIndex);
                if (long.TryParse(fromFileId, out long fileType) &&
                    fileType.ToString().StartsWith(toFileId.ToString().Substring(0, 3)))
                {
                    FR2_LOG.Log($"ReplaceReference: fromFileId {fromFileId} to File Id {toFileId}");
                    return line.Replace(fromFileId, toFileId.ToString());
                }
                FR2_LOG.LogWarning($"[Skip] Difference file type: {fromFileId} -> {toFileId}");
            } else
            {
                FR2_LOG.LogWarning("Cannot parse fileID in the line.");
            }
            return line;
        }

        internal bool ReplaceReference(string fromGUID, string toGUID, long toFileId, TerrainData terrain = null, HashSet<long> targetFileIds = null)
        {
            if (IsMissing)
            {
                return false;
            }

            if (IsReferencable)
            {
                if (!File.Exists(m_assetPath))
                {
                    state = AssetState.MISSING;
                    return false;
                }

                try
                {
                    var sb = new StringBuilder();
                    string text = File.ReadAllText(assetPath);
                    var currentIndex = 0;

                    while (currentIndex < text.Length)
                    {
                        int lineEndIndex = text.IndexOfAny(new[] { '\r', '\n' }, currentIndex);
                        if (lineEndIndex == -1)
                        {
                            lineEndIndex = text.Length;
                        }

                        string line = text.Substring(currentIndex, lineEndIndex - currentIndex);

                        // Check if the line contains the GUID and possibly the fileID
                        if (line.Contains(fromGUID) && TargetHasFileId(line, targetFileIds))
                        {
                            line = ReplaceFileIdIfNeeded(line, toFileId);
                            line = line.Replace(fromGUID, toGUID);
                        }

                        sb.Append(line);

                        // Skip through any EOL characters
                        while (lineEndIndex < text.Length)
                        {
                            char c = text[lineEndIndex];
                            if (c == '\r' || c == '\n')
                            {
                                sb.Append(c);
                                lineEndIndex++;
                            }
                            break;
                        }

                        currentIndex = lineEndIndex;
                    }

                    File.WriteAllText(assetPath, sb.ToString());
                    //AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.Default);
                    return true;
                } catch (Exception e)
                {
                    state = AssetState.MISSING;
                    FR2_LOG.LogWarning("Replace Reference error :: " + e + "\n" + m_assetPath);
                }

                return false;
            }

            if (type == AssetType.TERRAIN)
            {
                var fromObj = FR2_Unity.LoadAssetWithGUID<UnityObject>(fromGUID);
                var toObj = FR2_Unity.LoadAssetWithGUID<UnityObject>(toGUID);
                var found = 0;

                // var terrain = AssetDatabase.LoadAssetAtPath(assetPath, typeof(Object)) as TerrainData;

                if (fromObj is Texture2D)
                {
                    DetailPrototype[] arr = terrain.detailPrototypes;
                    for (var i = 0; i < arr.Length; i++)
                    {
                        if (arr[i].prototypeTexture == (Texture2D)fromObj)
                        {
                            found++;
                            arr[i].prototypeTexture = (Texture2D)toObj;
                        }
                    }

                    terrain.detailPrototypes = arr;
                    FR2_Terrain.ReplaceTerrainTextureDatas(terrain, (Texture2D)fromObj, (Texture2D)toObj);
                }

                if (fromObj is GameObject go)
                {
                    TreePrototype[] arr2 = terrain.treePrototypes;
                    for (var i = 0; i < arr2.Length; i++)
                    {
                        if (arr2[i].prefab != go) continue;
                        found++;
                        arr2[i].prefab = (GameObject)toObj;
                    }

                    terrain.treePrototypes = arr2;
                }

                // EditorUtility.SetDirty(terrain);
                // AssetDatabase.SaveAssets();
                // FR2_Unity.UnloadUnusedAssets();
                return found > 0;
            }

            FR2_LOG.LogWarning("Something wrong, should never be here - Ignored <" + m_assetPath +
                "> : not a readable type, can not replace ! " + type);
            return false;
        }

    }
}
