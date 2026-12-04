using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    /// <summary>
    /// Unified Selection Manager for FindReference2
    /// 
    /// ARCHITECTURE:
    /// - Main coordinator with clean separation of concerns
    /// - Instance ID caching for optimal performance
    /// - Async processing for large selections (50+ objects)
    /// - Debounced notifications to prevent spam
    /// 
    /// COMPONENTS:
    /// - FR2_SceneSelection: GameObject/Component selection (int instanceIds)
    /// - FR2_AssetSelection: Asset selection (GUID/FileID pairs)
    /// - Instance ID caches: Fast lookup for repeated selections
    /// 
    /// PERFORMANCE FEATURES:
    /// - O(1) asset vs scene object detection via caching
    /// - O(1) GUID lookups for known objects
    /// - Time-sliced processing prevents Unity freezing
    /// - Persistent caches survive selection changes
    /// 
    /// USAGE:
    /// - Subscribe to FR2_SelectionManager.SelectionChanged
    /// - Access via Instance.SceneSelection or Instance.AssetSelection
    /// - Automatic Unity version compatibility (2018.1+ vs older)
    /// </summary>
    [InitializeOnLoad]
    internal class FR2_SelectionManager
    {
        private static FR2_SelectionManager _instance;
        
        private static readonly HashSet<int> sceneObjectInstanceIds = new HashSet<int>();
        private static readonly HashSet<int> assetObjectInstanceIds = new HashSet<int>();
        
        private const int ASYNC_THRESHOLD = 0;
        
        private bool pendingNotification = false;
        private int processingVersion = 0;
        private UnityObject[] currentBatch = null;
        private FR2_TimeSlice timeSlicer = null;

        static FR2_SelectionManager()
        {
        }

        internal static void EnsureActive()
        {
            if (!FR2_OperationGate.Policy.allowSelectionTracking) return;
            if (_instance != null) return;
            if (!FR2_Cache.isReady)
            {
                FR2_Cache.onReady -= EnsureActiveOnReady;
                FR2_Cache.onReady += EnsureActiveOnReady;
                return;
            }
            Initialize();
        }

        private static void EnsureActiveOnReady()
        {
            FR2_Cache.onReady -= EnsureActiveOnReady;
            EnsureActive();
        }

        internal static void Pause()
        {
            if (_instance == null) return;
            Selection.selectionChanged -= _instance.OnUnitySelectionChanged;
            _instance.timeSlicer?.Stop();
            _instance = null;
        }

        internal static bool TryGetActive(out FR2_SelectionManager manager, bool ensure = false)
        {
            manager = null;
            if (!FR2_OperationGate.Policy.allowSelectionTracking) return false;
            if (!FR2_Cache.isReady) return false;
            if (_instance != null)
            {
                manager = _instance;
                return true;
            }

            if (!ensure) return false;
            EnsureActive();
            if (_instance == null) Initialize();
            manager = _instance;
            return manager != null;
        }

        public static FR2_SelectionManager Instance
        {
            get
            {
                if (_instance != null) return _instance;
                if (!FR2_OperationGate.Policy.allowSelectionTracking) return null;
                if (!FR2_Cache.isReady)
                {
                    FR2_LOG.LogWarning("Should not initialize SelectionManager before FR2_Cache ready!");
                    return null;
                }

                Initialize();
                return _instance;
            }
        }

        private FR2_SceneSelection sceneSelection;
        private FR2_AssetSelection assetSelection;
        private UnityObject[] cachedUnitySelection = Array.Empty<UnityObject>();
        public FR2_SceneSelection SceneSelection => sceneSelection;
        public FR2_AssetSelection AssetSelection => assetSelection;

        public bool IsSelectingSceneObjects => sceneSelection?.Count > 0;
        public bool IsSelectingAssets => assetSelection?.Count > 0;
        public bool HasSelection => TotalCount > 0;
        public int TotalCount => (sceneSelection?.Count ?? 0) + (assetSelection?.Count ?? 0);

        private static void Initialize()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (!FR2_OperationGate.Policy.allowSelectionTracking) return;

            if (_instance != null)
            {
                FR2_LOG.LogWarning("FR2_SelectionManager already initialized - cleaning up first");
                Cleanup();
            }

            _instance = new FR2_SelectionManager();
            _instance.InitializeInstance();

            AssemblyReloadEvents.beforeAssemblyReload -= Cleanup;
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
            AssemblyReloadEvents.beforeAssemblyReload -= ClearInstanceIdCaches;
            AssemblyReloadEvents.beforeAssemblyReload += ClearInstanceIdCaches;
        }

        private void InitializeInstance()
        {
            // Initialize selections
            sceneSelection = new FR2_SceneSelection();
            assetSelection = new FR2_AssetSelection();

            // Create reusable time slicer (one instance for lifetime)
            timeSlicer = new FR2_TimeSlice(
                () => currentBatch?.Length ?? 0,
                ProcessSingleObject,
                OnProcessingComplete
            );
            timeSlicer.jobName = "Selection";

            // Subscribe to Unity events (idempotent)
            Selection.selectionChanged -= OnUnitySelectionChanged;
            Selection.selectionChanged += OnUnitySelectionChanged;

            // Initialize with current selection
            RefreshFromUnitySelection();
        }

        public UnityObject[] GetUnitySelection()
        {
            return cachedUnitySelection ?? Array.Empty<UnityObject>();
        }

        private void RefreshFromUnitySelection()
        {
            var newSelection = Selection.objects ?? Array.Empty<UnityObject>();
            if (AreSelectionsEqual(cachedUnitySelection, newSelection)) return;

            cachedUnitySelection = newSelection;
            processingVersion++;
            timeSlicer?.Stop();
            
            sceneSelection.Clear();
            assetSelection.Clear();
            
            if (newSelection.Length == 0)
            {
                ScheduleNotification();
                return;
            }
            
            if (newSelection.Length <= ASYNC_THRESHOLD)
            {
                ProcessBatchSync(newSelection);
                ScheduleNotification();
            }
            else
            {
                currentBatch = newSelection;
                timeSlicer.Start();
            }
        }
        
        private void ScheduleNotification()
        {
            if (pendingNotification) return;
            
            pendingNotification = true;
            FR2_Defer.Once(NotifySelectionChanged);
        }
        
        private void NotifySelectionChanged()
        {
            pendingNotification = false;
            
            if (!FR2_OperationGate.Policy.allowSelectionTracking) return;
            if (FR2_SettingExt.disable) return;
            if (FR2_Cache.status != FR2_Status.Ready) return;
            
            FR2_Event.DispatchGlobal<SelectionChangedEvent>();
        }

        private static bool AreSelectionsEqual(UnityObject[] selection1, UnityObject[] selection2)
        {
            if (selection1 == null && selection2 == null) return true;
            if (selection1 == null || selection2 == null) return false;
            if (selection1.Length != selection2.Length) return false;

            // Order matters for selection comparison
            for (int i = 0; i < selection1.Length; i++)
            {
                if (selection1[i] != selection2[i]) return false;
            }

            return true;
        }

        private void ProcessBatchSync(UnityObject[] batch)
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Selection.ProcessBatchSync))
            {
                for (int i = 0; i < batch.Length; i++)
                {
                    AddObjectToSelection(batch[i]);
                }
            }
        }
        
        private void ProcessSingleObject(int index)
        {
            if (currentBatch == null || index >= currentBatch.Length) return;
            AddObjectToSelection(currentBatch[index]);
        }
        private void AddObjectToSelection(UnityObject obj)
        {
            if (obj == null) return;
            var instanceId = FR2_Unity.GetInstanceId(obj);
            if (TryAddCachedSceneObject(obj, instanceId)) return;
            if (TryAddCachedAsset(obj, instanceId)) return;
            
            AddNewObjectToSelection(obj, instanceId);
        }
        
        private bool TryAddCachedSceneObject(UnityObject obj, int instanceId)
        {
            if (!sceneObjectInstanceIds.Contains(instanceId)) return false;
            
            AddToSceneSelection(obj);
            return true;
        }
        
        private bool TryAddCachedAsset(UnityObject obj, int instanceId)
        {
            if (!assetObjectInstanceIds.Contains(instanceId)) return false;
            if (assetSelection.AddByInstanceId(instanceId)) return true;

            assetObjectInstanceIds.Remove(instanceId);
            return false;
        }
        
        private void AddNewObjectToSelection(UnityObject obj, int instanceId)
        {
            if (AssetDatabase.Contains(obj))
            {
                assetObjectInstanceIds.Add(instanceId);
                assetSelection.AddAssetCached(obj, instanceId);
            }
            else
            {
                sceneObjectInstanceIds.Add(instanceId);
                AddToSceneSelection(obj);
            }
        }
        
        private void AddToSceneSelection(UnityObject obj)
        {
            switch (obj)
            {
                case GameObject go:
                    sceneSelection.AddGameObject(go);
                    break;
                case Component comp when comp.gameObject != null:
                    sceneSelection.AddGameObject(comp.gameObject);
                    break;
            }
        }
        
        // Called when async processing completes
        private void OnProcessingComplete()
        {
            currentBatch = null;
            ScheduleNotification();
        }

        private void OnUnitySelectionChanged()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Selection.SelectionChanged))
            {
                if (FR2_SettingExt.disable) return;
                RefreshFromUnitySelection();
            }
        }
        
        public static void Cleanup()
        {
            if (_instance == null) return;
            
            Selection.selectionChanged -= _instance.OnUnitySelectionChanged;
            _instance.timeSlicer?.Stop();
            _instance = null;
        }
        
        public static void ClearInstanceIdCaches()
        {
            FR2_Cache.ClearPerformanceCaches();
            sceneObjectInstanceIds.Clear();
            assetObjectInstanceIds.Clear();
        }
        
        public static (int guidCacheSize, int sceneObjectCacheSize, int assetObjectCacheSize) GetCacheStats()
        {
            return (FR2_Cache.instanceIdToGuidLocalIdCache.Count, sceneObjectInstanceIds.Count, assetObjectInstanceIds.Count);
        }
        
        public static (string guid, long localId) GetCachedGuidAndLocalId(UnityObject obj)
        {
            FR2_Cache.TryGetGUIDAndLocalFileIdentifier(obj, out string guid, out long localId);
            return (guid, localId);
        }

        internal class FR2_SceneSelection
        {
            private readonly HashSet<int> instanceIds = new HashSet<int>();
            private readonly Dictionary<int, GameObject> gameObjects = new Dictionary<int, GameObject>();

            // Cached array - updated only when collection changes
            private GameObject[] cachedGameObjectArray = Array.Empty<GameObject>();
            private bool arrayDirty = false;

            public int Count => instanceIds.Count;
            public IReadOnlyCollection<int> InstanceIds => instanceIds;
            public IReadOnlyCollection<GameObject> GameObjects => gameObjects.Values;

            public void AddGameObject(UnityObject obj)
            {
                if (obj == null) return;

                GameObject go = obj as GameObject ?? (obj as Component)?.gameObject;
                if (go == null) return;

                int instanceId = FR2_Unity.GetInstanceId(go);
                if (instanceIds.Add(instanceId))
                {
                    gameObjects[instanceId] = go;
                    arrayDirty = true;
                }
            }

            public void Remove(int instanceId)
            {
                if (instanceIds.Remove(instanceId))
                {
                    gameObjects.Remove(instanceId);
                    arrayDirty = true;
                }
            }

            public bool Contains(int instanceId)
            {
                return instanceIds.Contains(instanceId);
            }

            public bool Contains(GameObject go)
            {
                return go != null && instanceIds.Contains(FR2_Unity.GetInstanceId(go));
            }

            public void Clear()
            {
                instanceIds.Clear();
                gameObjects.Clear();
                arrayDirty = true;
            }

            public GameObject[] ToArray()
            {
                if (arrayDirty)
                {
                    // OPTIMIZED: Replace LINQ with manual filtering to avoid allocations
                    var validGameObjects = new List<GameObject>(gameObjects.Count);
                    foreach (var go in gameObjects.Values)
                    {
                        if (go != null)
                        {
                            validGameObjects.Add(go);
                        }
                    }
                    cachedGameObjectArray = validGameObjects.ToArray();
                    arrayDirty = false;
                }

                return cachedGameObjectArray;
            }
        }

        internal class FR2_AssetSelection
        {
            private readonly Dictionary<string, AssetEntry> assets = new Dictionary<string, AssetEntry>();

            // Cached arrays - updated only when collection changes
            private string[] cachedGuidsArray = Array.Empty<string>();
            private bool guidArrayDirty = false;

            public int Count => assets.Count;
            public IReadOnlyCollection<string> AssetGuids => assets.Keys;
            public IReadOnlyCollection<AssetEntry> AssetEntries => assets.Values;

            public struct AssetEntry
            {
                public string guid;
                public long fileId;

                public AssetEntry(string guid, long fileId)
                {
                    this.guid = guid;
                    this.fileId = fileId;
                }

                public string AssetPath => FR2_Cache.GUIDToAssetPath(guid);
            }

            public void AddAsset(UnityObject obj)
            {
                if (obj == null) return;
                AddAssetCached(obj, FR2_Unity.GetInstanceId(obj));
            }

            public bool AddByInstanceId(int instanceId)
            {
                if (FR2_Cache.instanceIdToGuidLocalIdCache.TryGetValue(instanceId, out var cached))
                    return TryAddGuid(cached.guid, cached.localId);

                string guid = FR2_Cache.GetGuidByInstanceId(instanceId);
                if (string.IsNullOrEmpty(guid)) return false;
                return TryAddGuid(guid, -1);
            }

            public void AddAssetCached(UnityObject obj, int instanceId)
            {
                if (obj == null) return;
                if (!FR2_Cache.TryGetGUIDAndLocalFileIdentifier(obj, out string guid, out long fileId)) return;
                TryAddGuid(guid, fileId);
            }

            private bool TryAddGuid(string guid, long fileId)
            {
                if (string.IsNullOrEmpty(guid) || assets.ContainsKey(guid)) return false;

                assets[guid] = new AssetEntry(guid, fileId);
                guidArrayDirty = true;
                return true;
            }

            public void Remove(string guid)
            {
                if (assets.Remove(guid))
                {
                    guidArrayDirty = true;
                }
            }

            public bool Contains(string guid)
            {
                return assets.ContainsKey(guid);
            }

            public void Clear()
            {
                assets.Clear();
                guidArrayDirty = true;
            }

            public string[] GetGuids()
            {
                if (guidArrayDirty)
                {
                    // OPTIMIZED: Avoid LINQ ToArray() allocation
                    cachedGuidsArray = new string[assets.Count];
                    int index = 0;
                    foreach (string guid in assets.Keys)
                    {
                        cachedGuidsArray[index++] = guid;
                    }
                    guidArrayDirty = false;
                }

                return cachedGuidsArray;
            }

            public AssetEntry? GetAssetEntry(string guid)
            {
                if (assets.TryGetValue(guid, out var entry)) return entry;
                return null;
            }
            
        }
    }
}