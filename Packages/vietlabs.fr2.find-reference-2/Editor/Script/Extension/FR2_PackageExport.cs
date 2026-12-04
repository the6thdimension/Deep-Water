using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal static class FR2_PackageExport
    {
        enum ExportPath { None, NewPackageApi, LegacyAssetDatabase }

        static ExportPath _path = ExportPath.None;
        static bool _resolved;
        static MethodInfo _newExport;
        static ConstructorInfo _newParamsCtor;
        static MethodInfo _legacyExport;

        static void EnsureResolved()
        {
            if (_resolved) return;
            _resolved = true;

            Assembly editorAsm = typeof(Editor).Assembly;
            Type packageT = editorAsm.GetType("UnityEditor.AssetPackage.Package");
            Type paramsT = editorAsm.GetType("UnityEditor.AssetPackage.ExportPackageParameters");
            if (packageT != null && paramsT != null)
            {
                _newExport = packageT.GetMethod("Export", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { paramsT }, null);
                _newParamsCtor = paramsT.GetConstructor(new[]
                {
                    typeof(string[]), typeof(string), typeof(string), typeof(ExportPackageOptions)
                });
                if (_newExport != null && _newParamsCtor != null)
                {
                    _path = ExportPath.NewPackageApi;
                    return;
                }
            }

            _legacyExport = typeof(AssetDatabase).GetMethod("ExportPackage",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string[]), typeof(string) }, null);
            if (_legacyExport != null) _path = ExportPath.LegacyAssetDatabase;
        }

        internal static bool TryExport(string[] assetPaths, string packagePath, out string error)
        {
            error = null;
            if (assetPaths == null || assetPaths.Length == 0)
            {
                error = "No asset paths to export.";
                return false;
            }
            if (string.IsNullOrEmpty(packagePath))
            {
                error = "Package output path is empty.";
                return false;
            }

            EnsureResolved();
            if (_path == ExportPath.None)
            {
                error = "No supported Unity package export API found.";
                return false;
            }

            string dir = Path.GetDirectoryName(packagePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            DateTime before = File.Exists(packagePath) ? File.GetLastWriteTimeUtc(packagePath) : DateTime.MinValue;

            try
            {
                if (_path == ExportPath.NewPackageApi)
                {
                    object parameters = _newParamsCtor.Invoke(new object[]
                    {
                        assetPaths, packagePath, null, ExportPackageOptions.Default
                    });
                    _newExport.Invoke(null, new[] { parameters });
                }
                else _legacyExport.Invoke(null, new object[] { assetPaths, packagePath });
            }
            catch (Exception ex)
            {
                Exception report = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null
                    ? tie.InnerException
                    : ex;
                error = "Package export failed: " + report.Message;
                return false;
            }

            if (!File.Exists(packagePath))
            {
                error = "Package file was not created: " + packagePath;
                return false;
            }

            if (new FileInfo(packagePath).Length == 0)
            {
                error = "Package file is empty: " + packagePath;
                return false;
            }

            if (before != DateTime.MinValue && File.GetLastWriteTimeUtc(packagePath) <= before)
            {
                error = "Package file was not refreshed: " + packagePath;
                return false;
            }

            return true;
        }
    }
}
