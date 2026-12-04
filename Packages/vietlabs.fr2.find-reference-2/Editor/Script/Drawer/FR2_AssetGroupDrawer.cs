using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;

namespace vietlabs.fr2
{
    internal static class FR2_AssetGroupDrawer
    {
        // ------------------------------- STATIC -----------------------------

        private static readonly string[] FilterIconExtensions =
        {
            ".unity", ".prefab", ".fbx", ".mat", ".png",
            ".mp4", ".wav", ".cs", ".txt", ".shader",
            ".anim", ".ttf", ".asset", null
        };

        private static readonly string[][] FilterIconLookup =
        {
            new[] { "SceneAsset Icon", "d_SceneAsset Icon" },
            new[] { "d_Prefab Icon", "Prefab Icon" },
            new[] { "Mesh Icon", "d_PrefabModel Icon" },
            new[] { "d_Material Icon", "Material Icon", "d_TreeEditor.Material" },
            new[] { "d_Texture Icon", "Texture Icon" },
            new[] { "d_VideoClip Icon", "VideoClip Icon" },
            new[] { "d_AudioClip Icon", "AudioClip Icon" },
            new[] { "cs Script Icon", "dll Script Icon" },
            new[] { "TextScriptImporter Icon", "TextAsset Icon" },
            new[] { "d_Shader Icon", "Shader Icon" },
            new[] { "d_AnimationClip Icon", "AnimationClip Icon" },
            new[] { "TrueTypeFontImporter Icon", "d_TrueTypeFontImporter Icon", "Font Icon", "d_Font Icon" },
            new[] { "ScriptableObject Icon", "d_ScriptableObject Icon" },
            new[] { "DefaultAsset Icon" }
        };

        internal static readonly FR2_AssetGroup[] FILTERS =
        {
            new FR2_AssetGroup("Scene", ".unity"),
            new FR2_AssetGroup("Prefab", ".prefab"),
            new FR2_AssetGroup("Model", ".3df", ".3dm", ".3dmf", ".3dv", ".3dx", ".c5d", ".lwo", ".lws", ".ma", ".mb",
                ".mesh", ".vrl", ".wrl", ".wrz", ".fbx", ".dae", ".3ds", ".dxf", ".obj", ".skp", ".max", ".blend"),
            new FR2_AssetGroup("Material", ".mat", ".cubemap", ".physicsmaterial"),
            new FR2_AssetGroup("Texture", ".ai", ".apng", ".png", ".bmp", ".cdr", ".dib", ".eps", ".exif", ".ico", ".icon",
                ".j", ".j2c", ".j2k", ".jas", ".jiff", ".jng", ".jp2", ".jpc", ".jpe", ".jpeg", ".jpf", ".jpg", "jpw",
                "jpx", "jtf", ".mac", ".omf", ".qif", ".qti", "qtif", ".tex", ".tfw", ".tga", ".tif", ".tiff", ".wmf",
                ".psd", ".exr", ".rendertexture"),
            new FR2_AssetGroup("Video", ".asf", ".asx", ".avi", ".dat", ".divx", ".dvx", ".mlv", ".m2l", ".m2t", ".m2ts",
                ".m2v", ".m4e", ".m4v", "mjp", ".mov", ".movie", ".mp21", ".mp4", ".mpe", ".mpeg", ".mpg", ".mpv2",
                ".ogm", ".qt", ".rm", ".rmvb", ".wmv", ".xvid", ".flv"),
            new FR2_AssetGroup("Audio", ".mp3", ".wav", ".ogg", ".aif", ".aiff", ".mod", ".it", ".s3m", ".xm"),
            new FR2_AssetGroup("Script", ".cs", ".js", ".boo", ".h"),
            new FR2_AssetGroup("Text", ".txt", ".json", ".xml", ".bytes", ".sql"),
            new FR2_AssetGroup("Shader", ".shader", ".cginc", ".shadervariants"),
            new FR2_AssetGroup("Animation", ".anim", ".controller", ".overridecontroller", ".mask"),
            new FR2_AssetGroup("Font", ".ttf", ".otf", ".dfont", ".ttc"),
            new FR2_AssetGroup("Unity Asset", ".asset", ".guiskin", ".flare", ".fontsettings", ".prefs", ".playable", ".signal"),
            new FR2_AssetGroup("Others") //
        };

        private static readonly Texture[] FilterIconCache = new Texture[FILTERS.Length];

        internal const float TypeChipWidth = 46f;

        public static GUIContent GetFilterToggleContent(int typeIndex, int count)
        {
            string name = FILTERS[typeIndex].name;
            string tooltip = $"{name} ({count})";
            Texture icon = GetFilterIcon(typeIndex);
            return new GUIContent(FormatCountLabel(count), icon, tooltip);
        }

        public static float GetFilterToggleWidth(int typeIndex, int count)
        {
            return TypeChipWidth;
        }

        private static string FormatCountLabel(int count)
        {
            return count > 99 ? "99+" : count.ToString();
        }

        public static Texture GetFilterIcon(int typeIndex)
        {
            if (typeIndex < 0 || typeIndex >= FilterIconCache.Length) return null;
            Texture cached = FilterIconCache[typeIndex];
            if (cached != null) return cached;

            Texture icon = null;
            if (typeIndex < FilterIconLookup.Length)
                icon = TryLoadIcons(FilterIconLookup[typeIndex]);

            if (icon == null && typeIndex < FilterIconExtensions.Length && !string.IsNullOrEmpty(FilterIconExtensions[typeIndex]))
                icon = AssetDatabase.GetCachedIcon("Assets/fr2_probe" + FilterIconExtensions[typeIndex]);

            if (icon == null)
                icon = EditorGUIUtility.IconContent("DefaultAsset Icon").image;

            FilterIconCache[typeIndex] = icon;
            return icon;
        }

        private static Texture TryLoadIcons(string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                Texture tex = FR2_Icon.TryLoadIconSilent(names[i]);
                if (tex != null) return tex;
            }

            return null;
        }

        private static FR2_IgnoreDrawer _ignore;
        private static FR2_IgnoreDrawer ignore
        {
            get
            {
                if (_ignore == null) _ignore = new FR2_IgnoreDrawer();

                return _ignore;
            }
        }

        public static int GetIndex(string ext)
        {
            // Normalize extension to lowercase for case-insensitive comparison
            string normalizedExt = ext?.ToLowerInvariant() ?? "";
            
            for (var i = 0; i < FILTERS.Length - 1; i++)
            {
                if (FILTERS[i].extension.Contains(normalizedExt)) return i;
            }

            return FILTERS.Length - 1; //Others
        }

        public static bool DrawSearchFilter()
        {
            int n = FILTERS.Length;
            var nCols = 4;
            int nRows = Mathf.CeilToInt(n / (float)nCols);
            var result = false;

            using (HzLayout(EditorStyles.toolbar))
            {
                if (GUILayout.Button("All", EditorStyles.toolbarButton) && !FR2_Setting.IsIncludeAllType())
                {
                    FR2_Setting.IncludeAllType();
                    result = true;
                }

                if (GUILayout.Button("None", EditorStyles.toolbarButton) && (FR2_Setting.GetExcludeType() != -1))
                {
                    FR2_Setting.ExcludeAllType();
                    result = true;
                }
            }

            using (HzLayout())
            {
                for (var i = 0; i < nCols; i++)
                {
                    using (VtLayout())
                    {
                        for (var j = 0; j < nRows; j++)
                        {
                            int idx = i * nCols + j;
                            if (idx >= n) break;

                            bool s = !FR2_Setting.IsTypeExcluded(idx);
                            bool s1 = GUILayout.Toggle(s, FILTERS[idx].name);
                            if (s1 != s)
                            {
                                result = true;
                                FR2_Setting.ToggleTypeExclude(idx);
                            }
                        }
                    }
                    if ((i + 1) * nCols >= n) break;
                }
            }

            return result;
        }

        public static void SetDirtyIgnore()
        {
            ignore.SetDirty();
        }

        public static bool DrawIgnoreFolder()
        {
            var change = false;
            ignore.Draw();
            return change;
        }

        public static bool DrawScopeFolder()
        {
            return FR2_ScopeDrawer.Draw();
        }
    }
}
