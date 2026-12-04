using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.IO;

using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal class FR2_Unity
    {
#pragma warning disable CS0618
        internal static int SceneCount => EditorSceneManager.sceneCount;

        internal static int LoadedSceneCount
        {
#if UNITY_2022_2_OR_NEWER
            get => SceneManager.loadedSceneCount;
#else
            get => EditorSceneManager.loadedSceneCount;
#endif
        }

        internal static Scene GetSceneAt(int index) => EditorSceneManager.GetSceneAt(index);
        internal static Scene GetActiveScene() => EditorSceneManager.GetActiveScene();
#pragma warning restore CS0618

        // Unity 6.3: EntityId converts to and from the instance id losslessly, while its GetHashCode is not reversible.
        // A hash key only resolves through _entityIdCache, which a domain reload empties.
        internal static int GetInstanceId(UnityObject obj)
        {
#if UNITY_6000_4_OR_NEWER
            EntityId entityId = obj.GetEntityId();
            int key = entityId.GetHashCode();
            _entityIdCache[key] = entityId;
            return key;
#else
            return obj.GetInstanceID();
#endif
        }

        internal static UnityObject InstanceIdToObject(int instanceId)
        {
#if UNITY_6000_5_OR_NEWER
            if (!_entityIdCache.TryGetValue(instanceId, out EntityId entityId))
            {
                entityId = EntityId.FromULong((ulong)(uint)instanceId);
                _entityIdCache[instanceId] = entityId;
            }
            return EditorUtility.EntityIdToObject(entityId);
#elif UNITY_6000_4_OR_NEWER
            if (_entityIdCache.TryGetValue(instanceId, out EntityId entityId))
                return EditorUtility.EntityIdToObject(entityId);
#pragma warning disable CS0618
            return EditorUtility.InstanceIDToObject(instanceId);
#pragma warning restore CS0618
#elif UNITY_6000_3_OR_NEWER
            return EditorUtility.EntityIdToObject(instanceId);
#else
            return EditorUtility.InstanceIDToObject(instanceId);
#endif
        }

        internal static string GetAssetPathByInstanceId(int instanceId)
        {
#if UNITY_6000_5_OR_NEWER
            if (!_entityIdCache.TryGetValue(instanceId, out EntityId entityId))
            {
                entityId = EntityId.FromULong((ulong)(uint)instanceId);
                _entityIdCache[instanceId] = entityId;
            }
            return AssetDatabase.GetAssetPath(entityId);
#elif UNITY_6000_4_OR_NEWER
            if (_entityIdCache.TryGetValue(instanceId, out EntityId entityId))
                return AssetDatabase.GetAssetPath(entityId);
#pragma warning disable CS0618
            return AssetDatabase.GetAssetPath(EditorUtility.InstanceIDToObject(instanceId));
#pragma warning restore CS0618
#elif UNITY_6000_3_OR_NEWER
            return AssetDatabase.GetAssetPath((EntityId)instanceId);
#else
            return AssetDatabase.GetAssetPath(instanceId);
#endif
        }

#if UNITY_6000_4_OR_NEWER
        private static readonly Dictionary<int, EntityId> _entityIdCache = new Dictionary<int, EntityId>(256);
#endif

#if UNITY_6000_5_OR_NEWER
        // Keys are 32-bit EntityId hashes and only this cache maps them back (the 64-bit layout differs between 6.5 and 6.6).
        // Objects and their EntityIds survive a domain reload, so the cache is carried over in SessionState.
        private const string ENTITY_KEYS = "FR2.EntityIdCache.Keys";
        private const string ENTITY_HIGH = "FR2.EntityIdCache.High";
        private const string ENTITY_LOW = "FR2.EntityIdCache.Low";

        [InitializeOnLoadMethod]
        private static void CarryEntityIdCacheAcrossReload()
        {
            int[] keys = SessionState.GetIntArray(ENTITY_KEYS, Array.Empty<int>());
            int[] high = SessionState.GetIntArray(ENTITY_HIGH, Array.Empty<int>());
            int[] low = SessionState.GetIntArray(ENTITY_LOW, Array.Empty<int>());
            for (int i = 0; i < keys.Length && i < high.Length && i < low.Length; i++)
                _entityIdCache[keys[i]] = EntityId.FromULong(((ulong)(uint)high[i] << 32) | (uint)low[i]);

            AssemblyReloadEvents.beforeAssemblyReload += SaveEntityIdCache;
        }

        private static void SaveEntityIdCache()
        {
            var keys = new int[_entityIdCache.Count];
            var high = new int[_entityIdCache.Count];
            var low = new int[_entityIdCache.Count];
            int i = 0;
            foreach (var kvp in _entityIdCache)
            {
                ulong id = EntityId.ToULong(kvp.Value);
                keys[i] = kvp.Key;
                high[i] = (int)(id >> 32);
                low[i] = (int)(uint)id;
                i++;
            }
            SessionState.SetIntArray(ENTITY_KEYS, keys);
            SessionState.SetIntArray(ENTITY_HIGH, high);
            SessionState.SetIntArray(ENTITY_LOW, low);
        }
#endif

#if UNITY_6000_4_OR_NEWER
        internal static int EntityIdToInstanceId(EntityId entityId)
        {
            int key = entityId.GetHashCode();
            _entityIdCache[key] = entityId;
            return key;
        }

        internal static UnityObject EntityIdToObject(EntityId entityId)
        {
            return EditorUtility.EntityIdToObject(entityId);
        }

        internal static ulong EntityIdToULong(EntityId entityId)
        {
            return EntityId.ToULong(entityId);
        }

        internal static ulong GetEntityIdKey(UnityObject obj)
        {
            return EntityId.ToULong(obj.GetEntityId());
        }

        internal static int GetCreateEventInstanceId(CreateGameObjectHierarchyEventArgs evt)
        {
            return EntityIdToInstanceId(evt.entityId);
        }

        internal static int GetDestroyEventInstanceId(DestroyGameObjectHierarchyEventArgs evt)
        {
            return EntityIdToInstanceId(evt.entityId);
        }
#elif UNITY_2022_1_OR_NEWER
        internal static int GetCreateEventInstanceId(CreateGameObjectHierarchyEventArgs evt)
        {
            return evt.instanceId;
        }

        internal static int GetDestroyEventInstanceId(DestroyGameObjectHierarchyEventArgs evt)
        {
            return evt.instanceId;
        }
#endif

        internal static bool isEditorPlaying;
        internal static bool isEditorUpdating;
        internal static bool isEditorCompiling;
        internal static bool isEditorPlayingOrWillChangePlaymode;

        private static int highlightCounter = 0;

        public static void RefreshEditorStatus()
        {
            isEditorPlaying = EditorApplication.isPlaying;
            isEditorUpdating = EditorApplication.isUpdating;
            isEditorCompiling = EditorApplication.isCompiling;
            isEditorPlayingOrWillChangePlaymode = EditorApplication.isPlayingOrWillChangePlaymode;
        }

        public static HashSet<string> _Selection_AssetGUIDs;


        public static string[] Selection_AssetGUIDs
        {
            get
            {
                UnityObject[] objs = Selection.objects;

                _Selection_AssetGUIDs = new HashSet<string>();
                foreach (UnityObject item in objs)
                {
                    {
                        try
                        {
                            var (guid, fileId) = FR2_SelectionManager.GetCachedGuidAndLocalId(item);
                            if (!string.IsNullOrEmpty(guid)) _Selection_AssetGUIDs.Add(guid + "/" + fileId);
                        } 
                        catch (Exception ex) 
                        { 
                            FR2_LOG.LogWarning($"Failed to get GUID/FileID for asset {item?.name}: {ex.Message}");
                        }
                    }
                }

                return Selection.assetGUIDs;
            }
        }

        private const string ArrayDataSegment = ".Array.data[";

        public static void PingAndHighlight(
            Component component,
            string propertyPath,
            float glowSeconds = 5f)
        {
            if (component == null) return;

            if (Event.current != null)
            {
                EditorApplication.delayCall += () => PingAndHighlight(component, propertyPath, glowSeconds);
                return;
            }
            
            var window = EditorWindow.focusedWindow as FR2_WindowAll;
            if (window != null) window.smartLock.SetPingLockState(FR2_SmartLock.PingLockState.Scene);
            
            Selection.activeGameObject = component.gameObject;
            EditorGUIUtility.PingObject(component.gameObject);
            CollapseAllComponentsExcept(component);
            ActiveEditorTracker.sharedTracker.ForceRebuild();
            ExpandPropertyGroups(component, propertyPath);
            
            EditorApplication.delayCall += () =>
            {
                if (window != null) window.smartLock.SetPingLockState(FR2_SmartLock.PingLockState.Scene);
                Selection.activeGameObject = component.gameObject;
                FocusInspectorWindow();
                ExpandPropertyGroups(component, propertyPath);
                
                EditorApplication.delayCall += () =>
                {
                    ExpandPropertyGroups(component, propertyPath);
                    highlightCounter++;
                    var currentHighlightId = highlightCounter;
                    var success = TriggerHighlight(component, propertyPath);
                    if (success)
                    {
                        StopHighlightAt(currentHighlightId, EditorApplication.timeSinceStartup + glowSeconds);
                        return;
                    }
                    
                    FR2_LOG.Log($"Can not highlight property <{propertyPath}> in Inspector <{component.GetType().Name}>\nThe Inspector might be locked or the property is hidden\n\n");
                };
            };
        }

        private static bool TriggerHighlight(Component component, string propertyPath)
        {
            if (TryHighlightProperty(component, propertyPath)) return true;

            var bracketPath = propertyPath.Replace(ArrayDataSegment, "[");
            if (bracketPath != propertyPath && TryHighlightProperty(component, bracketPath)) return true;

            for (var parentPath = propertyPath; ;)
            {
                int lastDot = parentPath.LastIndexOf('.');
                if (lastDot <= 0) break;
                parentPath = parentPath.Substring(0, lastDot);
                if (TryHighlightProperty(component, parentPath)) return true;
                var parentBracket = parentPath.Replace(ArrayDataSegment, "[");
                if (parentBracket != parentPath && TryHighlightProperty(component, parentBracket)) return true;
            }

            int rootDot = propertyPath.IndexOf('.');
            return TryHighlightProperty(component, rootDot < 0 ? propertyPath : propertyPath.Substring(0, rootDot));
        }

        private static bool TryHighlightProperty(Component component, string propertyPath)
        {
            if (string.IsNullOrEmpty(propertyPath)) return false;
            if (Highlight(propertyPath)) return true;

            int lastDot = propertyPath.LastIndexOf('.');
            if (lastDot > 0 && lastDot < propertyPath.Length - 1)
            {
                if (Highlight(propertyPath.Substring(lastDot + 1))) return true;
            }

            if (component == null) return false;

            var serializedObject = new SerializedObject(component);
            serializedObject.Update();
            var prop = serializedObject.FindProperty(propertyPath);
            if (prop == null) return false;

            if (!string.IsNullOrEmpty(prop.displayName) && Highlight(prop.displayName)) return true;
            if (!string.IsNullOrEmpty(prop.name) && prop.name != propertyPath && Highlight(prop.name)) return true;
            return false;
        }
        
        private static bool Highlight(string label)
        {
            if (string.IsNullOrEmpty(label)) return false;
            var result = false;
            var saved = Debug.unityLogger.logEnabled;
            
            try
            {
                Debug.unityLogger.logEnabled = false;
                result = Highlighter.Highlight("Inspector", label, HighlightSearchMode.Identifier)
                    || Highlighter.Highlight("Inspector", label, HighlightSearchMode.Auto)
                    || Highlighter.Highlight("Inspector", label, HighlightSearchMode.PrefixLabel);
                if (result) return true;

                var nicified = ObjectNames.NicifyVariableName(label);
                if (nicified == label) return false;
                return Highlighter.Highlight("Inspector", nicified, HighlightSearchMode.Auto)
                    || Highlighter.Highlight("Inspector", nicified, HighlightSearchMode.PrefixLabel);
            }
            catch (Exception ex)
            {
                FR2_LOG.LogWarning($"Failed to Highlight property <{label}>\n{ex.Message}");
            }
            finally
            {
                if (saved) Debug.unityLogger.logEnabled = true;
            }
            return result;
        }

        private static void FocusInspectorWindow()
        {
            var inspectorType = typeof(EditorWindow).Assembly.GetType("UnityEditor.InspectorWindow");
            if (inspectorType == null) return;
            var inspector = EditorWindow.GetWindow(inspectorType, false, null, false);
            inspector?.Focus();
        }

        private static void StopHighlightAt(int highlightId, double stopTime)
        {
            void Check()
            {
                if (highlightCounter > highlightId)
                {
                    EditorApplication.update -= Check;
                    return;
                }

                if (EditorApplication.timeSinceStartup < stopTime) return;
                Highlighter.Stop();
                EditorApplication.update -= Check;
            }
            
            EditorApplication.update += Check;
        }
        
        private static void CollapseAllComponentsExcept(Component targetComponent)
        {
            if (targetComponent == null) return;
            var allComponents = targetComponent.gameObject.GetComponents<Component>();
            for (int i = 0; i < allComponents.Length; i++)
            {
                var comp = allComponents[i];
                InternalEditorUtility.SetIsInspectorExpanded(comp, comp == targetComponent);
            }
        }

        private static void ExpandPropertyGroups(Component component, string propertyPath)
        {
            if (component == null || string.IsNullOrEmpty(propertyPath)) return;

            var serializedObject = new SerializedObject(component);
            serializedObject.Update();
            ExpandAncestorProperties(serializedObject, propertyPath);
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ExpandAncestorProperties(SerializedObject serializedObject, string propertyPath)
        {
            for (var current = propertyPath; !string.IsNullOrEmpty(current);)
            {
                var prop = serializedObject.FindProperty(current);
                if (prop != null && prop.hasVisibleChildren) prop.isExpanded = true;

                int lastDot = current.LastIndexOf('.');
                if (lastDot <= 0) break;
                current = current.Substring(0, lastDot);
            }
        }

        private static readonly Lazy<Dictionary<int, string>> HashClassesNormalLazy =
            new Lazy<Dictionary<int, string>>(() => new Dictionary<int, string>
            {
                { 1, "UnityEngine.GameObject" },
                { 2, "UnityEngine.Component" },
                { 4, "UnityEngine.Transform" },
                { 8, "UnityEngine.Behaviour" },
                { 12, "UnityEngine.ParticleAnimator" },
                { 15, "UnityEngine.EllipsoidParticleEmitter" },
                { 20, "UnityEngine.Camera" },
                { 21, "UnityEngine.Material" },
                { 23, "UnityEngine.MeshRenderer" },
                { 25, "UnityEngine.Renderer" },
                { 26, "UnityEngine.ParticleRenderer" },
                { 27, "UnityEngine.Texture" },
                { 28, "UnityEngine.Texture2D" },
                { 33, "UnityEngine.MeshFilter" },
                { 41, "UnityEngine.OcclusionPortal" },
                { 43, "UnityEngine.Mesh" },
                { 45, "UnityEngine.Skybox" },
                { 47, "UnityEngine.QualitySettings" },
                { 48, "UnityEngine.Shader" },
                { 49, "UnityEngine.TextAsset" },
                { 50, "UnityEngine.Rigidbody2D" },
                { 53, "UnityEngine.Collider2D" },
                { 54, "UnityEngine.Rigidbody" },
                { 56, "UnityEngine.Collider" },
                { 57, "UnityEngine.Joint" },
                { 58, "UnityEngine.CircleCollider2D" },
                { 59, "UnityEngine.HingeJoint" },
                { 60, "UnityEngine.PolygonCollider2D" },
                { 61, "UnityEngine.BoxCollider2D" },
                { 62, "UnityEngine.PhysicsMaterial2D" },
                { 64, "UnityEngine.MeshCollider" },
                { 65, "UnityEngine.BoxCollider" },
                { 68, "UnityEngine.EdgeCollider2D" },
                { 72, "UnityEngine.ComputeShader" },
                { 74, "UnityEngine.AnimationClip" },
                { 75, "UnityEngine.ConstantForce" },
                { 81, "UnityEngine.AudioListener" },
                { 82, "UnityEngine.AudioSource" },
                { 83, "UnityEngine.AudioClip" },
                { 84, "UnityEngine.RenderTexture" },
                { 87, "UnityEngine.MeshParticleEmitter" },
                { 88, "UnityEngine.ParticleEmitter" },
                { 89, "UnityEngine.Cubemap" },
                { 90, "Avatar" },
                { 92, "UnityEngine.GUILayer" },
                { 93, "UnityEngine.RuntimeAnimatorController" },
                { 95, "UnityEngine.Animator" },
                { 96, "UnityEngine.TrailRenderer" },
                { 102, "UnityEngine.TextMesh" },
                { 104, "UnityEngine.RenderSettings" },
                { 108, "UnityEngine.Light" },
                { 111, "UnityEngine.Animation" },
                { 114, "UnityEngine.MonoBehaviour" },
                { 115, "UnityEditor.MonoScript" },
                { 117, "UnityEngine.Texture3D" },
                { 119, "UnityEngine.Projector" },
                { 120, "UnityEngine.LineRenderer" },
                { 121, "UnityEngine.Flare" },
                { 123, "UnityEngine.LensFlare" },
                { 124, "UnityEngine.FlareLayer" },
                { 128, "UnityEngine.Font" },
                { 129, "UnityEditor.PlayerSettings" },
                { 131, "UnityEngine.GUITexture" },
                { 132, "UnityEngine.GUIText" },
                { 133, "UnityEngine.GUIElement" },
                { 134, "UnityEngine.PhysicMaterial" },
                { 135, "UnityEngine.SphereCollider" },
                { 136, "UnityEngine.CapsuleCollider" },
                { 137, "UnityEngine.SkinnedMeshRenderer" },
                { 138, "UnityEngine.FixedJoint" },
                { 142, "UnityEngine.AssetBundle" },
                { 143, "UnityEngine.CharacterController" },
                { 144, "UnityEngine.CharacterJoint" },
                { 145, "UnityEngine.SpringJoint" },
                { 146, "UnityEngine.WheelCollider" },
                { 152, "UnityEngine.MovieTexture" },
                { 153, "UnityEngine.ConfigurableJoint" },
                { 154, "UnityEngine.TerrainCollider" },
                { 156, "UnityEngine.TerrainData" },
                { 157, "UnityEngine.LightmapSettings" },
                { 158, "UnityEngine.WebCamTexture" },
                { 159, "UnityEditor.EditorSettings" },
                { 162, "UnityEditor.EditorUserSettings" },
                { 164, "UnityEngine.AudioReverbFilter" },
                { 165, "UnityEngine.AudioHighPassFilter" },
                { 166, "UnityEngine.AudioChorusFilter" },
                { 167, "UnityEngine.AudioReverbZone" },
                { 168, "UnityEngine.AudioEchoFilter" },
                { 169, "UnityEngine.AudioLowPassFilter" },
                { 170, "UnityEngine.AudioDistortionFilter" },
                { 171, "UnityEngine.SparseTexture" },
                { 180, "UnityEngine.AudioBehaviour" },
                { 182, "UnityEngine.WindZone" },
                { 183, "UnityEngine.Cloth" },
                { 192, "UnityEngine.OcclusionArea" },
                { 193, "UnityEngine.Tree" },
                { 198, "UnityEngine.ParticleSystem" },
                { 199, "UnityEngine.ParticleSystemRenderer" },
                { 200, "UnityEngine.ShaderVariantCollection" },
                { 205, "UnityEngine.LODGroup" },
                { 207, "UnityEngine.Motion" },
                { 212, "UnityEngine.SpriteRenderer" },
                { 213, "UnityEngine.Sprite" },
                { 215, "UnityEngine.ReflectionProbe" },
                { 218, "UnityEngine.Terrain" },
                { 220, "UnityEngine.LightProbeGroup" },
                { 221, "UnityEngine.AnimatorOverrideController" },
                { 222, "UnityEngine.CanvasRenderer" },
                { 223, "UnityEngine.Canvas" },
                { 224, "UnityEngine.RectTransform" },
                { 225, "UnityEngine.CanvasGroup" },
                { 226, "UnityEngine.BillboardAsset" },
                { 227, "UnityEngine.BillboardRenderer" },
                { 229, "UnityEngine.AnchoredJoint2D" },
                { 230, "UnityEngine.Joint2D" },
                { 231, "UnityEngine.SpringJoint2D" },
                { 232, "UnityEngine.DistanceJoint2D" },
                { 233, "UnityEngine.HingeJoint2D" },
                { 234, "UnityEngine.SliderJoint2D" },
                { 235, "UnityEngine.WheelJoint2D" },
                { 246, "UnityEngine.PhysicsUpdateBehaviour2D" },
                { 247, "UnityEngine.ConstantForce2D" },
                { 248, "UnityEngine.Effector2D" },
                { 249, "UnityEngine.AreaEffector2D" },
                { 250, "UnityEngine.PointEffector2D" },
                { 251, "UnityEngine.PlatformEffector2D" },
                { 252, "UnityEngine.SurfaceEffector2D" },
                { 258, "UnityEngine.LightProbes" },
                { 290, "UnityEngine.AssetBundleManifest" },
                { 1003, "UnityEditor.AssetImporter" },
                { 1004, "UnityEditor.AssetDatabase" },
                { 1006, "UnityEditor.TextureImporter" },
                { 1007, "UnityEditor.ShaderImporter" },
                { 1011, "UnityEngine.AvatarMask" },
                { 1020, "UnityEditor.AudioImporter" },
                { 1029, "UnityEditor.DefaultAsset" },
                { 1032, "UnityEditor.SceneAsset" },
                { 1035, "UnityEditor.MonoImporter" },
                { 1040, "UnityEditor.ModelImporter" },
                { 1042, "UnityEditor.TrueTypeFontImporter" },
                { 1044, "UnityEditor.MovieImporter" },
                { 1045, "UnityEditor.EditorBuildSettings" },
                { 1050, "UnityEditor.PluginImporter" },
                { 1051, "UnityEditor.EditorUserBuildSettings" },
                { 1105, "UnityEditor.HumanTemplate" },
                { 1110, "UnityEditor.SpeedTreeImporter" },
                { 1113, "UnityEditor.LightmapParameters" }
            });

        public static Dictionary<int, string> HashClassesNormal => HashClassesNormalLazy.Value;

        //private static Texture2D _whiteTexture;
        //public static Texture2D whiteTexture {
        //	get {
        //		return EditorGUIUtility.whiteTexture;

        //		#if UNITY_5_0_OR_NEWER
        //		return EditorGUIUtility.whiteTexture;
        //		#else
        //		if (_whiteTexture != null) return _whiteTexture;
        //		_whiteTexture = new Texture2D(1,1, TextureFormat.RGBA32, false);
        //        _whiteTexture.SetPixel(0, 0, Color.white);
        //		_whiteTexture.hideFlags = HideFlags.DontSave;
        //		return _whiteTexture;
        //		#endif
        //	}
        //}

        public static T LoadAssetAtPath<T>(string path) where T : UnityObject
        {
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        public static void SetWindowTitle(EditorWindow window, string title)
        {
            window.titleContent = FR2_GUIContent.FromString(title);
        }

        public static void GetCompilingPhase(string path, out bool isPlugin, out bool isEditor)
        {
            isPlugin = path.StartsWith("Assets/Plugins/", StringComparison.Ordinal)
                || path.StartsWith("Assets/Standard Assets/", StringComparison.Ordinal)
                || path.StartsWith("Assets/Pro Standard Assets/", StringComparison.Ordinal);

            isEditor = path.Contains("/Editor/");
        }

        public static T LoadAssetWithGUID<T>(string guid) where T : UnityObject
        {
            if (string.IsNullOrEmpty(guid)) return null;

            string path = FR2_Cache.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) return null;

            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        public static void UnloadUnusedAssets()
        {
            EditorUtility.UnloadUnusedAssetsImmediate();
            Resources.UnloadUnusedAssets();
        }

        internal static int Epoch(DateTime time)
        {
            return (int)(time.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        internal static bool DrawToggle(ref bool v, string label)
        {
            bool v1 = GUILayout.Toggle(v, label);
            if (v1 != v)
            {
                v = v1;
                return true;
            }

            return false;
        }

        internal static bool DrawToggleToolbar(ref bool v, string label, float width)
        {
            bool v1 = GUILayout.Toggle(v, label, EditorStyles.toolbarButton, GUILayout.Width(width));
            if (v1 != v)
            {
                v = v1;
                return true;
            }

            return false;
        }

        internal static bool DrawToggleToolbar(ref bool v, GUIContent icon, float width)
        {
            bool v1 = GUILayout.Toggle(v, icon, EditorStyles.toolbarButton, GUILayout.Width(width));
            if (v1 != v)
            {
                v = v1;
                return true;
            }

            return false;
        }

        internal static EditorWindow FindEditor(string className)
        {
            EditorWindow[] list = Resources.FindObjectsOfTypeAll<EditorWindow>();
            foreach (EditorWindow item in list)
            {
                if (item.GetType().FullName == className) return item;
            }

            return null;
        }

        internal static void RepaintAllEditor(string className)
        {
            EditorWindow[] list = Resources.FindObjectsOfTypeAll<EditorWindow>();

            foreach (EditorWindow item in list)
            {
#if FR2_DEV
			Debug.Log(item.GetType().FullName);
#endif

                if (item.GetType().FullName != className) continue;

                item.Repaint();
            }
        }

        internal static void RepaintProjectWindows()
        {
            RepaintAllEditor("UnityEditor.ProjectBrowser");
        }

        internal static void RepaintFR2Windows()
        {
            RepaintAllEditor("vietlabs.fr2.FR2_Window");
        }

        internal static void ExportSelection()
        {
            Type packageExportT = null;

#if UNITY_6000_4_OR_NEWER
            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
#else
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
#endif
            {
                packageExportT = assembly.GetType("UnityEditor.PackageExport");
                if (packageExportT != null) break;
            }

            if (packageExportT == null)
            {
                FR2_LOG.LogWarning("Export Package Error : UnityEditor.PackageExport not found !");
                return;
            }
            
            EditorWindow panel = EditorWindow.GetWindow(packageExportT, true, "Exporting package");
            var prop1 = "m_IncludeDependencies";
            var prop2 = "m_IncludeScripts";
            
            FieldInfo includeDependencyField = packageExportT.GetField(prop1, BindingFlags.NonPublic | BindingFlags.Instance);
            if (includeDependencyField == null)
            {
                FR2_LOG.LogWarning("Export Package error : " + prop1 + " not found !");
                // return;
            }
            
            FieldInfo includeScriptField = packageExportT.GetField(prop2, BindingFlags.NonPublic | BindingFlags.Instance);
            if (includeScriptField == null)
            {
	            FR2_LOG.LogWarning("Export Package error : " + prop2 + " not found !");
	            // return;
            }
            
            MethodInfo methodInfo =
                packageExportT.GetMethod("BuildAssetList", BindingFlags.NonPublic | BindingFlags.Instance);
            if (methodInfo == null)
            {
                FR2_LOG.LogWarning("Export Package error : BuildAssetList method not found !");
                return;
            }

            includeDependencyField?.SetValue(panel, false);
            includeScriptField?.SetValue(panel, false);
            methodInfo.Invoke(panel, null);
            panel.Repaint();
        }


        public static Type GetType(string typeName)
        {
            var type = Type.GetType(typeName);
            if (type != null) return type;

#if UNITY_6000_4_OR_NEWER
            foreach (Assembly a in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
#else
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
#endif
            {
                type = a.GetType(typeName);
                if (type != null) return type;
            }

            return null;
        }

        public static IEnumerable<Transform> GetAllChild(Transform root)
        {
            yield return root;
            if (root.childCount <= 0) yield break;

            for (var i = 0; i < root.childCount; i++)
            {
                foreach (Transform item in GetAllChild(root.GetChild(i)))
                {
                    yield return item;
                }
            }
        }


        public static IEnumerable<UnityObject> GetAllRefObjects(GameObject obj)
        {
            return obj.GetAllObjectReferences();
        }

        
#if FR2_DEV
		[MenuItem("Tools/Test Prefab")]
		static void TestPrefab()
		{
			GetPrefabParent(Selection.activeGameObject);
		}
#endif

        public static string GetPrefabParent(UnityObject obj)
        {
            if (obj is GameObject go) return GetPrefabGUID(go);
            if (obj is Component comp) return GetPrefabGUID(comp.gameObject);
            return string.Empty;
        }

        public static string GetGameObjectPath(GameObject obj, bool includeMe = true)
        {
            return GetHierarchyPath(obj, includeMe);
        }

        public static bool CheckIsPrefab(GameObject obj)
        {
            return IsPrefabInstance(obj);
        }

        private static string GetPrefabGUID(GameObject obj)
        {
            var prefabParent = PrefabUtility.GetCorrespondingObjectFromOriginalSource(obj);
            if (prefabParent != null)
            {
                return FR2_Cache.AssetPathToGUID(AssetDatabase.GetAssetPath(prefabParent));
            }
            return string.Empty;
        }

        private const string PrefabModePrefix = "Prefab Mode in Context/";

        private static string GetHierarchyPath(GameObject obj, bool includeMe = true)
        {
            if (obj == null) return string.Empty;

            var path = string.Empty;
            var current = obj.transform;

            var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            Transform prefabRoot = prefabStage != null ? prefabStage.prefabContentsRoot?.transform : null;

            while (current != null)
            {
                if (current == obj.transform && !includeMe)
                {
                    current = current.parent;
                    continue;
                }

                if (prefabRoot != null && (current == prefabRoot || current == prefabRoot.parent))
                {
                    current = current.parent;
                    continue;
                }

                path = current.name + (string.IsNullOrEmpty(path) ? "" : "/" + path);
                current = current.parent;
            }

            if (path.StartsWith(PrefabModePrefix))
                path = path.Substring(PrefabModePrefix.Length);

            return path;
        }

        private static bool IsPrefabInstance(GameObject obj)
        {
            return PrefabUtility.IsPartOfPrefabInstance(obj);
        }






        public static SerializedProperty[] xGetSerializedProperties(UnityObject go, bool processArray)
        {
            var so = new SerializedObject(go);
            return so.GetAllProperties(processArray);
        }

        public static List<SerializedProperty> xGetSOArray(SerializedProperty prop)
        {
            int size = prop.arraySize;
            var result = new List<SerializedProperty>();

            for (var i = 0; i < size; i++)
            {
                SerializedProperty p = prop.GetArrayElementAtIndex(i);

                if (p.isArray)
                {
                    result.AddRange(xGetSOArray(p.Copy()));
                } else
                {
                    result.Add(p.Copy());
                }
            }

            return result;
        }




        public static void BackupAndDeleteAssets(FR2_Ref[] assets)
        {
            var fileName = DateTime.Now.ToString("yyMMdd_HHmmss");

            FR2_Ref[] list = assets;
            var result = new List<string>();


            var selectedList = new List<string>();

            foreach (FR2_Ref item in list)
            {
                if (item.asset == null) continue;
                string oPath = item.asset.assetPath.Replace("\\", "/");
                if (!oPath.StartsWith("Assets/")) continue;
                result.Add(item.asset.assetPath);

                if (item.isSelected()) selectedList.Add(item.asset.assetPath);
            }
            if (selectedList.Count != 0) result = selectedList;
            Directory.CreateDirectory("Library/FR2/");
            string backupPath = "Library/FR2/bk_" + fileName + ".unitypackage";
            // Reflection avoids direct references to version-specific export APIs (see FR2_PackageExport).
            if (!FR2_PackageExport.TryExport(result.ToArray(), backupPath, out string exportError))
            {
                Debug.LogError("[FR2] Backup export failed: " + exportError);
                return;
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                for (var i = 0; i < result.Count; i++)
                {
                    AssetDatabase.DeleteAsset(result[i]);
                }
            } finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh();
            }

            FR2_Cache.DelayCheck4Changes();
        }




    }
}
