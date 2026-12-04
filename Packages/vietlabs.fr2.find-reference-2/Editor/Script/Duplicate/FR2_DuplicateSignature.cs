using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace vietlabs.fr2
{
    internal static class FR2_DuplicateSignature
    {
        // Unity writes the asset's own name into these YAML files, so a copy differs from its source by m_Name alone.
        private static readonly HashSet<string> NameEmbeddedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mat", ".prefab", ".asset", ".anim", ".controller", ".overrideController",
            ".physicMaterial", ".physicsMaterial2D", ".mask", ".flare", ".renderTexture", ".playable"
        };

        internal static bool EmbedsName(string extension)
        {
            return NameEmbeddedExtensions.Contains(extension);
        }

        // Two assets may merge only when content and import settings match; null when an asset to read is missing.
        internal static string Key(string assetPath)
        {
            string ext = Path.GetExtension(assetPath);
            string content = string.Empty;

            if (EmbedsName(ext))
            {
                if (!File.Exists(assetPath)) return null;

                string nameLine = "m_Name: " + Path.GetFileNameWithoutExtension(assetPath);
                content = HashLines(assetPath, line => line.Trim() == nameLine ? "m_Name:" : line);
            }

            string metaPath = assetPath + ".meta";
            string settings = File.Exists(metaPath) ? HashLines(metaPath, IgnoreGuid) : string.Empty;
            return ext.ToLowerInvariant() + "|" + content + "|" + settings;
        }

        // The guid line of a .meta is the only import setting a copy is expected to change.
        private static string IgnoreGuid(string line)
        {
            return line.StartsWith("guid: ", StringComparison.Ordinal) ? null : line;
        }

        private static string HashLines(string path, Func<string, string> normalizeLine)
        {
            var sb = new StringBuilder();
            foreach (string line in File.ReadLines(path))
            {
                string normalized = normalizeLine(line);
                if (normalized != null) sb.Append(normalized).Append('\n');
            }

            using (var sha = SHA1.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
            }
        }
    }
}
