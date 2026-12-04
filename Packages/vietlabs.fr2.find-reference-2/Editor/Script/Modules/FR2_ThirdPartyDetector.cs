using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace vietlabs.fr2
{
    internal static class FR2_ThirdPartyDetector
    {
        private static readonly PackageFingerprint[] KnownPackages =
        {
            new PackageFingerprint("DOTween", new[] { "DOTween.cs", "DOTweenAnimation.cs" }, "DG.Tweening"),
            new PackageFingerprint("TextMesh Pro", new[] { "TMP Settings.asset", "TMPro.asmdef" }, "TMPro"),
            new PackageFingerprint("Odin Inspector", new[] { "OdinInspectorVersion.cs" }, "Sirenix.OdinInspector"),
            new PackageFingerprint("Odin Validator", new[] { "OdinValidatorVersion.cs" }, "Sirenix.OdinValidator"),
            new PackageFingerprint("Rewired", new[] { "Rewired_Core.dll", "Rewired.dll" }, null),
            new PackageFingerprint("Photon PUN", new[] { "PhotonNetwork.cs", "PunClasses.cs" }, "Photon.Pun"),
            new PackageFingerprint("Photon Fusion", new[] { "NetworkRunner.cs" }, "Fusion"),
            new PackageFingerprint("Mirror", new[] { "NetworkManager.cs", "Mirror.asmdef" }, "Mirror"),
            new PackageFingerprint("Spine", new[] { "SkeletonRenderer.cs", "spine-unity.asmdef" }, "Spine.Unity"),
            new PackageFingerprint("FinalIK", new[] { "IK.cs", "RootMotion.FinalIK.asmdef" }, "RootMotion.FinalIK"),
            new PackageFingerprint("Amplify Shader Editor", new[] { "AmplifyShaderEditor.cs" }, null),
            new PackageFingerprint("NaughtyAttributes", new[] { "NaughtyAttributes.asmdef" }, "NaughtyAttributes"),
            new PackageFingerprint("UniTask", new[] { "UniTask.asmdef" }, "Cysharp.Threading.Tasks"),
            new PackageFingerprint("UniRx", new[] { "UniRx.asmdef" }, "UniRx"),
            new PackageFingerprint("Zenject", new[] { "DiContainer.cs", "Zenject.asmdef" }, "Zenject"),
            new PackageFingerprint("VContainer", new[] { "VContainer.asmdef" }, "VContainer"),
            new PackageFingerprint("Animancer", new[] { "Animancer.asmdef" }, "Animancer"),
            new PackageFingerprint("Easy Save", new[] { "ES3.cs" }, null),
            new PackageFingerprint("Best HTTP", new[] { "BestHTTP.asmdef" }, "BestHTTP"),
            new PackageFingerprint("I2 Localization", new[] { "I2.Loc.asmdef", "LocalizationManager.cs" }, "I2.Loc"),
            new PackageFingerprint("Lean", new[] { "LeanTouch.cs", "Lean.Common.asmdef" }, "Lean"),
            new PackageFingerprint("Feel", new[] { "MMFeedbacks.cs", "MoreMountains.Feedbacks.asmdef" }, "MoreMountains"),
            new PackageFingerprint("Shapes", new[] { "Shapes.asmdef" }, "Shapes"),
            new PackageFingerprint("Surge", new[] { "Surge.asmdef" }, null),
            new PackageFingerprint("Dreamteck Splines", new[] { "Dreamteck.Splines.asmdef" }, "Dreamteck.Splines"),
            new PackageFingerprint("Behavior Designer", new[] { "BehaviorDesigner.Runtime.asmdef" }, "BehaviorDesigner"),
            new PackageFingerprint("Dialogue System", new[] { "PixelCrushers.DialogueSystem.asmdef" }, "PixelCrushers"),
            new PackageFingerprint("Ink", new[] { "ink-engine-runtime.asmdef" }, "Ink"),
            new PackageFingerprint("Wwise", new[] { "AkSoundEngine.cs" }, null),
            new PackageFingerprint("FMOD", new[] { "FMODUnity.asmdef", "RuntimeManager.cs" }, "FMODUnity"),
        };

        private static HashSet<string> _recentlyAdded;
        internal static List<string> pendingDetection;
        internal static string pendingDetectionMessage;
        private static bool _autoDetectDone;

        internal static void AutoDetectOnFirstReady()
        {
            if (_autoDetectDone) return;
            _autoDetectDone = true;

            const string marker = "Library/FR2/third_party_checked";
            if (File.Exists(marker)) return;

            var ignoreSet = FR2_Setting.IgnoreAsset;
            var foundFolders = new HashSet<string>();
            var newFolders = new List<string>();
            ScanByFingerprint(foundFolders, ignoreSet, newFolders);
            ScanByHeuristic(foundFolders, ignoreSet, newFolders);

            if (newFolders.Count > 0)
            {
                pendingDetection = newFolders;
                pendingDetectionMessage = BuildPendingMessage(newFolders);
            }
            else
            {
                Directory.CreateDirectory("Library/FR2/");
                File.WriteAllText(marker, "done");
            }
        }

        internal static void DismissPendingDetection()
        {
            pendingDetection = null;
            pendingDetectionMessage = null;
            Directory.CreateDirectory("Library/FR2/");
            File.WriteAllText("Library/FR2/third_party_checked", "done");
        }

        internal static void AcceptPendingDetection()
        {
            if (pendingDetection == null) return;
            for (int i = 0; i < pendingDetection.Count; i++)
                FR2_Setting.AddIgnore(pendingDetection[i]);
            DismissPendingDetection();
        }

        internal static bool IsRecentlyAdded(string path)
        {
            return _recentlyAdded != null && _recentlyAdded.Contains(path);
        }

        internal static void ClearRecentlyAdded()
        {
            _recentlyAdded = null;
        }

        internal static int ScanAndExclude()
        {
            var ignoreSet = FR2_Setting.IgnoreAsset;
            var foundFolders = new HashSet<string>();
            var newFolders = new List<string>();

            ScanByFingerprint(foundFolders, ignoreSet, newFolders);
            ScanByHeuristic(foundFolders, ignoreSet, newFolders);

            if (newFolders.Count == 0) return 0;

            _recentlyAdded = new HashSet<string>();
            for (int i = 0; i < newFolders.Count; i++)
            {
                FR2_Setting.AddIgnore(newFolders[i]);
                _recentlyAdded.Add(newFolders[i]);
            }

            return newFolders.Count;
        }

        private static void ScanByFingerprint(HashSet<string> foundFolders, HashSet<string> ignoreSet, List<string> newFolders)
        {
            for (int i = 0; i < KnownPackages.Length; i++)
            {
                var fp = KnownPackages[i];
                string folder = FindPackageFolder(fp);
                if (folder == null) continue;
                if (foundFolders.Contains(folder)) continue;
                foundFolders.Add(folder);

                if (!IsAlreadyExcluded(folder, ignoreSet))
                    newFolders.Add(folder);
            }
        }

        private static void ScanByHeuristic(HashSet<string> foundFolders, HashSet<string> ignoreSet, List<string> newFolders)
        {
            ScanByAsmdef(foundFolders, ignoreSet, newFolders);
            ScanTopLevelFolders(foundFolders, ignoreSet, newFolders);
        }

        private static void ScanByAsmdef(HashSet<string> foundFolders, HashSet<string> ignoreSet, List<string> newFolders)
        {
            string[] asmdefs = AssetDatabase.FindAssets("t:AssemblyDefinitionAsset", new[] { "Assets" });
            for (int i = 0; i < asmdefs.Length; i++)
            {
                string asmdefPath = AssetDatabase.GUIDToAssetPath(asmdefs[i]);
                if (string.IsNullOrEmpty(asmdefPath)) continue;

                string folder = GetTopLevelFolder(asmdefPath);
                if (string.IsNullOrEmpty(folder)) continue;
                if (foundFolders.Contains(folder)) continue;
                if (!LooksLikeThirdParty(folder)) continue;

                foundFolders.Add(folder);
                if (!IsAlreadyExcluded(folder, ignoreSet))
                    newFolders.Add(folder);
            }
        }

        private static void ScanTopLevelFolders(HashSet<string> foundFolders, HashSet<string> ignoreSet, List<string> newFolders)
        {
            string[] subfolders = AssetDatabase.GetSubFolders("Assets");
            for (int i = 0; i < subfolders.Length; i++)
            {
                string folder = subfolders[i];
                if (foundFolders.Contains(folder)) continue;
                if (!LooksLikeThirdParty(folder)) continue;

                foundFolders.Add(folder);
                if (!IsAlreadyExcluded(folder, ignoreSet))
                    newFolders.Add(folder);
            }
        }

        private static bool LooksLikeThirdParty(string folder)
        {
            if (HasFileInFolder(folder, "LICENSE") || HasFileInFolder(folder, "LICENSE.md") || HasFileInFolder(folder, "LICENSE.txt")) return true;
            if (HasFileInFolder(folder, "README.md") || HasFileInFolder(folder, "README.txt")) return true;
            if (HasFileInFolder(folder, "package.json")) return true;
            if (HasFileInFolder(folder, "CHANGELOG.md")) return true;
            if (HasFileInFolder(folder, "CHANGELOG")) return true;
            if (HasFileInFolder(folder, "NOTICE")) return true;
            if (HasFileInFolder(folder, "NOTICE.md")) return true;
            if (HasFileInFolder(folder, "ThirdPartyNotices.txt")) return true;

            string[] dlls = AssetDatabase.FindAssets("t:DefaultAsset", new[] { folder });
            for (int j = 0; j < dlls.Length; j++)
            {
                string dllPath = AssetDatabase.GUIDToAssetPath(dlls[j]);
                if (dllPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return true;
            }

            string[] asmdefs = AssetDatabase.FindAssets("t:AssemblyDefinitionAsset", new[] { folder });
            if (asmdefs.Length > 0) return true;

            return false;
        }

        private static string FindPackageFolder(PackageFingerprint fp)
        {
            for (int m = 0; m < fp.markerFiles.Length; m++)
            {
                string marker = fp.markerFiles[m];
                string[] guids;

                if (marker.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase))
                    guids = AssetDatabase.FindAssets("t:AssemblyDefinitionAsset " + Path.GetFileNameWithoutExtension(marker), new[] { "Assets" });
                else if (marker.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                    guids = AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(marker), new[] { "Assets" });
                else if (marker.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    guids = AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(marker), new[] { "Assets" });
                else
                    guids = AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(marker), new[] { "Assets" });

                for (int g = 0; g < guids.Length; g++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[g]);
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!Path.GetFileName(path).Equals(marker, StringComparison.OrdinalIgnoreCase)) continue;

                    string folder = GetTopLevelFolder(path);
                    if (folder != null) return folder;
                }
            }

            return null;
        }

        private static string GetTopLevelFolder(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal)) return null;

            int firstSlash = assetPath.IndexOf('/', 7);
            if (firstSlash < 0) return null;

            return assetPath.Substring(0, firstSlash);
        }

        private static bool IsAlreadyExcluded(string folder, HashSet<string> ignoreSet)
        {
            if (ignoreSet.Contains(folder)) return true;
            foreach (string ignored in ignoreSet)
            {
                if (folder.StartsWith(ignored, StringComparison.OrdinalIgnoreCase) &&
                    folder.Length > ignored.Length && folder[ignored.Length] == '/')
                    return true;
            }
            return false;
        }

        private static bool HasFileInFolder(string folder, string fileName)
        {
            string fullPath = Path.Combine(folder, fileName);
            return File.Exists(fullPath);
        }

        private static string BuildPendingMessage(List<string> folders)
        {
            if (folders == null || folders.Count == 0) return string.Empty;

            var names = new string[folders.Count];
            for (int i = 0; i < folders.Count; i++)
                names[i] = Path.GetFileName(folders[i]);

            return $"Found {folders.Count} third-party packages ({string.Join(", ", names)}). Exclude from scanning?";
        }

        private class PackageFingerprint
        {
            public string packageName;
            public string[] markerFiles;
            public string asmdefNamespace;

            public PackageFingerprint(string name, string[] markers, string ns)
            {
                packageName = name;
                markerFiles = markers;
                asmdefNamespace = ns;
            }
        }
    }
}
