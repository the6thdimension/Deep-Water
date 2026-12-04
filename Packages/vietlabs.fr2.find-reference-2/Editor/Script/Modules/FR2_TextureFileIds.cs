using System.Collections.Generic;
using UnityEditor;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal static class FR2_TextureFileIds
    {
        // Merging swaps the GUID only, so a reference to a sprite stays valid only when the target texture has a sprite with the same fileID.
        // Null for assets that are not textures: their references are not checked.
        internal static HashSet<long> Of(string guid)
        {
            string path = FR2_Cache.GUIDToAssetPath(guid);
            if (AssetDatabase.GetMainAssetTypeAtPath(path) != typeof(UnityEngine.Texture2D)) return null;

            var ids = new HashSet<long>();
            foreach (UnityObject obj in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (obj != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string _, out long fileId)) ids.Add(fileId);
            }

            return ids;
        }
    }
}
