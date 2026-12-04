using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal partial class FR2_AssetOrganizer
    {
        private const string UNDO_DIR = "Library/FR2/Organizer";
        private const char SEP = '\t';
        private const int MAX_UNDO_RUNS = 10;

        private class MoveRecord
        {
            public string from;
            public string to;
            public bool isFolder;
        }

        private class RunRecord
        {
            public string label;
            public List<string> folders = new List<string>();
            public List<MoveRecord> moves = new List<MoveRecord>();
        }

        // One text file per run, named by timestamp; the sorted file list is the undo stack.
        private static List<string> _runFiles;

        private readonly List<MoveRecord> _runMoves = new List<MoveRecord>();
        private string _runLabel;
        private bool _recordUndo;

        internal static int UndoRunCount => GetRunFiles().Count;
        internal bool isProcessing => _isProcessing;

        internal void UndoLastRun()
        {
            var files = GetRunFiles();
            if (_isProcessing || files.Count == 0) return;

            string file = files[files.Count - 1];
            var run = ReadRun(file);
            if (!EditorUtility.DisplayDialog("Undo",
                    $"Move {run.moves.Count} assets of \"{run.label}\" back to where they were?", "Undo", "Cancel")) return;

            files.RemoveAt(files.Count - 1);
            File.Delete(file);

            _foldersToProcess = new HashSet<string>(run.folders.Where(Directory.Exists));
            BeginRun(run.label);
            _recordUndo = false;

            for (int i = run.moves.Count - 1; i >= 0; i--)
            {
                var record = run.moves[i];
                string src = AssetPathToAbs(record.to);
                string dst = AssetPathToAbs(record.from);

                if (!(record.isFolder ? Directory.Exists(src) : File.Exists(src)))
                {
                    _errorAssets.Add("Not found: " + record.to);
                    continue;
                }

                if (File.Exists(dst) || Directory.Exists(dst))
                {
                    _errorAssets.Add("Original path is taken: " + record.from);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                _plannedMoves.Add(new PlannedMove
                {
                    srcAsset = src,
                    srcMeta = src + ".meta",
                    dstAsset = dst,
                    dstMeta = dst + ".meta",
                    isFolder = record.isFolder
                });
            }

            RunPlannedMoves();
        }

        private void RecordMove(PlannedMove move)
        {
            if (NormalizePath(move.srcAsset).Equals(NormalizePath(move.dstAsset), StringComparison.OrdinalIgnoreCase)) return;

            _runMoves.Add(new MoveRecord
            {
                from = AbsToAssetPath(move.srcAsset),
                to = AbsToAssetPath(move.dstAsset),
                isFolder = move.isFolder
            });
        }

        private void SaveRunForUndo()
        {
            if (!_recordUndo || _runMoves.Count == 0) return;

            var lines = new List<string>(_runMoves.Count + _foldersToProcess.Count + 1) { _runLabel };
            foreach (string folder in _foldersToProcess) lines.Add("folder" + SEP + folder);
            foreach (var move in _runMoves) lines.Add((move.isFolder ? "dir" : "file") + SEP + move.from + SEP + move.to);

            Directory.CreateDirectory(UNDO_DIR);
            string file = UNDO_DIR + "/" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".txt";
            File.WriteAllLines(file, lines);

            var files = GetRunFiles();
            files.Add(file);
            while (files.Count > MAX_UNDO_RUNS)
            {
                File.Delete(files[0]);
                files.RemoveAt(0);
            }
        }

        private static RunRecord ReadRun(string file)
        {
            string[] lines = File.ReadAllLines(file);
            var run = new RunRecord { label = lines[0] };
            for (int i = 1; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split(SEP);
                if (parts[0] == "folder") run.folders.Add(parts[1]);
                else run.moves.Add(new MoveRecord { from = parts[1], to = parts[2], isFolder = parts[0] == "dir" });
            }
            return run;
        }

        private void MarkRunPathsChanged()
        {
            var paths = new List<string>();
            for (int i = 0; i < _runMoves.Count; i++)
                if (!_runMoves[i].isFolder) paths.Add(_runMoves[i].to);

            FR2_Cache.MarkAssetPathChanged(paths.ToArray());
        }

        private static void DeleteFolderIfEmpty(string assetFolder)
        {
            if (!Directory.Exists(assetFolder)) return;
            if (Directory.GetFileSystemEntries(assetFolder).Length > 0) return;

            Directory.Delete(assetFolder);
            if (File.Exists(assetFolder + ".meta")) File.Delete(assetFolder + ".meta");
        }

        private static string AbsToAssetPath(string absPath)
        {
            string projectRoot = Application.dataPath.Substring(0, Application.dataPath.Length - 6);
            return NormalizePath(absPath).Substring(NormalizePath(projectRoot).Length + 1);
        }

        private static List<string> GetRunFiles()
        {
            if (_runFiles != null) return _runFiles;

            _runFiles = Directory.Exists(UNDO_DIR) ? Directory.GetFiles(UNDO_DIR, "*.txt").Select(f => f.Replace('\\', '/')).ToList() : new List<string>();
            _runFiles.Sort(StringComparer.Ordinal);
            return _runFiles;
        }
    }
}
