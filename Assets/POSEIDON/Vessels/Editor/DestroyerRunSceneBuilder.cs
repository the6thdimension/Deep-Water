using System.IO;
using POSEIDON.Vessels.Authoring;
using POSEIDON.Vessels.Examples;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace POSEIDON.Vessels.Editor
{
    /// <summary>
    /// Builds the demo scene from the run's profiles, so the scene holds wiring and no numbers. Same
    /// pattern as Sea State's demo builder, and it uses the same sun and sky prefabs.
    /// </summary>
    public static class DestroyerRunSceneBuilder
    {
        public const string Root = "Assets/POSEIDON/Vessels";
        public const string ScenePath = Root + "/Examples/Scenes/DestroyerRun.unity";
        public const string RunPath = Root + "/ScriptableObjects/Profiles/Run.asset";
        private const string MaterialFolder = Root + "/Examples/Materials";
        private const string SunPrefabPath = "Assets/_ENVIRONMENT/Sun.prefab";
        private const string SkyPrefabPath = "Assets/_ENVIRONMENT/Sky and Fog Volume.prefab";

        [MenuItem("POSEIDON/Vessels/Build Destroyer Run Scene")]
        public static void Build()
        {
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                if (EditorSceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogError("[DestroyerRunSceneBuilder] An open scene has unsaved changes. Save it first; nothing was built.");
                    return;
                }
            }

            // Load assets only after the scene switch: opening a scene in Single mode unloads assets
            // nothing references, which leaves earlier references dead.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var run = AssetDatabase.LoadAssetAtPath<DestroyerRunSO>(RunPath);
            if (run == null)
            {
                Debug.LogError($"[DestroyerRunSceneBuilder] {RunPath} is missing; nothing was built.");
                return;
            }

            Material hullGrey = EnsureMaterial($"{MaterialFolder}/HullGrey.mat", new Color(0.42f, 0.44f, 0.47f));
            Material rhibOrange = EnsureMaterial($"{MaterialFolder}/RhibOrange.mat", new Color(0.95f, 0.38f, 0.08f));
            Material seaBlue = EnsureMaterial($"{MaterialFolder}/SeaBlue.mat", new Color(0.05f, 0.2f, 0.3f));

            InstantiatePrefab(SunPrefabPath);
            InstantiatePrefab(SkyPrefabPath);

            GameObject destroyer = BuildHullView("Destroyer", run.destroyer, hullGrey);
            GameObject rhib = BuildHullView("RHIB", run.rhib, rhibOrange);

            var seaGo = new GameObject("Reckoned Sea", typeof(MeshFilter), typeof(MeshRenderer));
            seaGo.GetComponent<MeshRenderer>().sharedMaterial = seaBlue;
            var seaView = seaGo.AddComponent<DestroyerRunSeaView>();

            var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraGo.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 30000f;
            cameraGo.AddComponent<HDAdditionalCameraData>();
            cameraGo.AddComponent<AudioListener>();

            var driverGo = new GameObject("Destroyer Run");
            var driver = driverGo.AddComponent<DestroyerRunDriver>();
            var serialized = new SerializedObject(driver);
            serialized.FindProperty("scenario").objectReferenceValue = run;
            serialized.FindProperty("destroyerView").objectReferenceValue = destroyer.transform;
            serialized.FindProperty("rhibView").objectReferenceValue = rhib.transform;
            serialized.FindProperty("viewCamera").objectReferenceValue = camera;
            serialized.FindProperty("seaView").objectReferenceValue = seaView;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var serializedSea = new SerializedObject(seaView);
            serializedSea.FindProperty("follow").objectReferenceValue = destroyer.transform;
            serializedSea.ApplyModifiedPropertiesWithoutUndo();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[DestroyerRunSceneBuilder] Built {ScenePath}.");
        }

        private static GameObject BuildHullView(string name, VesselProfileSO profile, Material material)
        {
            var hull = GameObject.CreatePrimitive(PrimitiveType.Cube);
            hull.name = name;
            hull.transform.localScale = new Vector3(profile.beamM, profile.heightM, profile.lengthM);
            hull.GetComponent<MeshRenderer>().sharedMaterial = material;
            // The reckoned world decides contacts. A collider left here would be a second, unused opinion.
            Object.DestroyImmediate(hull.GetComponent<BoxCollider>());
            return hull;
        }

        private static Material EnsureMaterial(string path, Color color)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                // The pipeline's default material: Shader.Find("Standard") would be pink under HDRP.
                material = new Material(GraphicsSettings.currentRenderPipeline.defaultMaterial);
                AssetDatabase.CreateAsset(material, path);
            }
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void InstantiatePrefab(string path)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogWarning($"[DestroyerRunSceneBuilder] {path} not found; skipped.");
                return;
            }
            PrefabUtility.InstantiatePrefab(prefab);
        }
    }
}
