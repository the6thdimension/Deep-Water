using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace vietlabs.fr2
{
    internal class FR2_EnumDrawer
    {

        [NonSerialized] internal EnumInfo fr2_enum;
        public int index;
        public string tooltip;

        public bool DrawLayout<T>(ref T enumValue, params GUILayoutOption[] options)
        {
            if (fr2_enum == null)
            {
                Type enumType = enumValue.GetType();
                fr2_enum = EnumInfo.Get(enumType);
                index = fr2_enum.IndexOf(enumValue);
            }

            if (Event.current.type == EventType.Repaint || Event.current.type == EventType.Layout)
            {
                GUILayout.Label(fr2_enum.contents[index], EditorStyles.toolbarPopup, options);
                return false;
            }

            int nIndex = EditorGUILayout.Popup(index, fr2_enum.contents, EditorStyles.toolbarPopup, options);
            if (nIndex == index)
            {
                // Debug.LogWarning($"Same index: {nIndex} | {index}");
                return false;
            }
            index = nIndex;
            enumValue = (T)fr2_enum.ValueAt(index);
            return true;
        }

        public bool Draw<T>(Rect rect, ref T enumValue)
        {
            if (fr2_enum == null)
            {
                Type enumType = enumValue.GetType();
                fr2_enum = EnumInfo.Get(enumType);
                index = fr2_enum.IndexOf(enumValue);
            }

            int currentIndex = fr2_enum.IndexOf(enumValue);
            if (currentIndex != index && currentIndex >= 0)
                index = currentIndex;

            if (Event.current.type == EventType.Layout) return false;
            if (Event.current.type == EventType.Repaint)
            {
                GUIContent content = fr2_enum.contents[index];
                if (!string.IsNullOrEmpty(tooltip)) content.tooltip = tooltip;
                GUI.Label(rect, content, EditorStyles.toolbarPopup);
                return false;
            }

            EditorGUI.BeginChangeCheck();
            int nIndex = EditorGUI.Popup(rect, index, fr2_enum.contents, EditorStyles.toolbarPopup);
            
            if (EditorGUI.EndChangeCheck() && nIndex != index)
            {
                index = nIndex;
                enumValue = (T)fr2_enum.ValueAt(index);
                return true;
            }

            return false;
        }
        internal class EnumInfo
        {
            public static readonly Dictionary<Type, EnumInfo> cache = new Dictionary<Type, EnumInfo>();
            private static readonly Dictionary<Array, EnumInfo> subsetCache = new Dictionary<Array, EnumInfo>();
            public readonly GUIContent[] contents;
            public readonly Array values;
            
            private readonly Dictionary<object, int> valueToIndexMap;
            
            public EnumInfo(Type enumType)
            {
                string[] names = Enum.GetNames(enumType);

                values = Enum.GetValues(enumType);
                contents = new GUIContent[names.Length];
                valueToIndexMap = new Dictionary<object, int>(names.Length);
                
                for (var i = 0; i < names.Length; i++)
                {
                    contents[i] = FR2_GUIContent.FromString(names[i]);
                    valueToIndexMap[values.GetValue(i)] = i;
                }
            }

            private EnumInfo(Array modes)
            {
                values = modes;
                contents = new GUIContent[modes.Length];
                valueToIndexMap = new Dictionary<object, int>(modes.Length);
                
                for (var i = 0; i < modes.Length; i++)
                {
                    object value = modes.GetValue(i);
                    contents[i] = FR2_GUIContent.FromString(value.ToString());
                    valueToIndexMap[value] = i;
                }
            }

            public static EnumInfo GetSubset(Array modes)
            {
                if (subsetCache.TryGetValue(modes, out EnumInfo result))
                    return result;

                result = new EnumInfo(modes);
                subsetCache[modes] = result;
                return result;
            }

            public static EnumInfo Get(Type type)
            {
                if (cache.TryGetValue(type, out EnumInfo result))
                    return result;

                result = new EnumInfo(type);
                cache.Add(type, result);
                return result;
            }

            public int IndexOf(object enumValue)
            {
                return valueToIndexMap.TryGetValue(enumValue, out int index) ? index : -1;
            }

            public object ValueAt(int index)
            {
                return values.GetValue(index);
            }
        }
    }
}
