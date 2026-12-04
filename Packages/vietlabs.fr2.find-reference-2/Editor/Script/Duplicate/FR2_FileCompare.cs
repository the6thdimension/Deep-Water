using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
namespace vietlabs.fr2
{
    internal class FR2_FileCompare
    {
        public static HashSet<FR2_Chunk> HashChunksNotComplete;
        internal static int streamClosedCount;
        private List<List<string>> cacheList;
        public List<FR2_Head> deads = new List<FR2_Head>();
        public List<FR2_Head> heads = new List<FR2_Head>();

        public int nChunks;
        public int nChunks2;
        public int nScaned;
        public Action<List<List<string>>> OnCompareComplete;
        public Action<List<List<string>>> OnCompareUpdate;

        // Verification tracking
        private Dictionary<string, float> verificationProgress = new Dictionary<string, float>();
        private Dictionary<string, int> verificationOrder = new Dictionary<string, int>();
        private Queue<string> verificationQueue = new Queue<string>();
        private string currentlyVerifying = null;
        private bool signatureScanComplete = false;

        private readonly List<List<string>> verifiedGroups = new List<List<string>>();
        private FR2_TimeSlice _signSlice;

        private int _progressId = -1;

        public bool isBusy;
        public bool isSigning;

        public float progress => Mathf.Min(nScaned / (float)Mathf.Max(1, nChunks2), 1f);
        public string progressText => (isSigning ? "Scanning " : "Verifying ") + nScaned + " / " + nChunks2;

        public void Reset(List<List<string>> list, List<string> nameEmbeddedPaths, Action<List<List<string>>> onUpdate, Action<List<List<string>>> onComplete)
        {
            nChunks = 0;
            nScaned = 0;
            nChunks2 = 0;
            _signSlice?.Stop();
            EndProgress(Progress.Status.Canceled);
            verifiedGroups.Clear();
            isBusy = false;
            isSigning = false;

            HashChunksNotComplete = new HashSet<FR2_Chunk>();

            if (heads.Count > 0)
            {
                for (var i = 0; i < heads.Count; i++)
                {
                    heads[i].CloseChunk();
                }
            }

            deads.Clear();
            heads.Clear();
            verificationProgress.Clear();
            verificationOrder.Clear();
            verificationQueue.Clear();
            currentlyVerifying = null;
            signatureScanComplete = true; // Since we're using fileInfoHash, signatures are already computed

            OnCompareUpdate = onUpdate;
            OnCompareComplete = onComplete;
            
            var paths = new List<string>(nameEmbeddedPaths);
            foreach (List<string> group in list) paths.AddRange(group);

            if (paths.Count == 0)
            {
                Finish();
                return;
            }

            isBusy = true;
            isSigning = true;
            nChunks2 = paths.Count;
            StartProgress();
            var keys = new Dictionary<string, string>(paths.Count);
            _signSlice = new FR2_TimeSlice(
                () => paths.Count,
                idx =>
                {
                    keys[paths[idx]] = FR2_DuplicateSignature.Key(paths[idx]);
                    nScaned++;
                },
                () => OnSigned(list, nameEmbeddedPaths, keys),
                (current, total) => ReportProgress());
            _signSlice.jobName = "DuplicateSignature";
            _signSlice.Start();
        }

        // Assets of a same-size group with different import settings, or name-embedded YAML with different content, never merge.
        private void OnSigned(List<List<string>> plainGroups, List<string> nameEmbeddedPaths, Dictionary<string, string> keys)
        {
            isSigning = false;
            FR2_LOG.Log($"[Duplicate] Signed {keys.Count} assets");
            verifiedGroups.AddRange(SplitByKey(nameEmbeddedPaths, keys));

            cacheList = new List<List<string>>();
            foreach (List<string> group in plainGroups) cacheList.AddRange(SplitByKey(group, keys));

            for (int i = cacheList.Count - 1; i >= 0; i--)
            {
                cacheList[i].RemoveAll(f => !File.Exists(f));
                if (cacheList[i].Count < 2) cacheList.RemoveAt(i);
            }

            nScaned = 0;
            nChunks2 = 0;
            if (cacheList.Count == 0)
            {
                Finish();
                return;
            }

            foreach (List<string> group in cacheList)
                nChunks2 += Mathf.CeilToInt(new FileInfo(group[0]).Length / (float)FR2_Head.chunkSize);

            // Sort groups by file size (smallest first for quicker processing)
            cacheList.Sort((a, b) => 
            {
                long sizeA = new FileInfo(a[0]).Length;
                long sizeB = new FileInfo(b[0]).Length;
                return sizeA.CompareTo(sizeB);
            });
            
            // Setup verification queue
            PrepareVerificationQueue();
        }
        
        private static List<List<string>> SplitByKey(List<string> paths, Dictionary<string, string> keys)
        {
            var byKey = new Dictionary<string, List<string>>();
            foreach (string path in paths)
            {
                string key = keys[path];
                if (key == null) continue;

                if (!byKey.TryGetValue(key, out List<string> group))
                {
                    group = new List<string>();
                    byKey.Add(key, group);
                }

                group.Add(path);
            }

            var result = new List<List<string>>();
            foreach (List<string> group in byKey.Values)
                if (group.Count > 1) result.Add(group);

            return result;
        }

        private void Finish()
        {
            isBusy = false;
            EndProgress(Progress.Status.Succeeded);
            Trigger(OnCompareComplete);
        }

        // Shows the scan in Unity's Background Tasks window and status bar.
        private void StartProgress()
        {
            _progressId = Progress.Start("FR2: Duplicates");
            Progress.RegisterCancelCallback(_progressId, () =>
            {
                Cancel();
                return true;
            });
        }

        private void ReportProgress()
        {
            if (Progress.Exists(_progressId)) Progress.Report(_progressId, progress, progressText);
            FR2_WindowRegistry.RepaintAll();
        }

        private void EndProgress(Progress.Status status)
        {
            if (Progress.Exists(_progressId)) Progress.Finish(_progressId, status);
            _progressId = -1;
        }

        // Unity marks the task canceled itself once the callback returns.
        private void Cancel()
        {
            _signSlice?.Stop();
            EditorApplication.update -= ReadChunkAsync;
            foreach (FR2_Head head in heads) head.CloseChunk();
            heads.Clear();
            isBusy = false;
            isSigning = false;
            _progressId = -1;
            FR2_WindowRegistry.RepaintAll();
        }

        private List<List<string>> CurrentResult()
        {
            List<List<string>> result = deads.Select(item => item.GetFiles()).ToList();
            result.AddRange(verifiedGroups);
            return result;
        }

        private void PrepareVerificationQueue()
        {
            // Create verification queue
            for (int i = 0; i < cacheList.Count; i++)
            {
                string groupKey = "Group-" + i;
                verificationQueue.Enqueue(groupKey);
                verificationOrder[groupKey] = i + 1;
                verificationProgress[groupKey] = 0f;
            }
            
            // Trigger initial update with hash-based results
            var preview = new List<List<string>>(verifiedGroups);
            preview.AddRange(cacheList);
            OnCompareUpdate?.Invoke(preview);

            // Start verification
            if (verificationQueue.Count > 0)
            {
                StartNextVerification();
            }
            else
            {
                Finish();
            }
        }
        
        private void StartNextVerification()
        {
            if (verificationQueue.Count > 0)
            {
                currentlyVerifying = verificationQueue.Dequeue();
                
                // Use existing byte-by-byte verification
                AddHead(cacheList[cacheList.Count - 1]);
                cacheList.RemoveAt(cacheList.Count - 1);
                
                EditorApplication.update -= ReadChunkAsync;
                EditorApplication.update += ReadChunkAsync;
            }
            else
            {
                // All verifications complete
                currentlyVerifying = null;
                Finish();
            }
        }
        
        public void PrioritizeGroup(string groupKey)
        {
            if (verificationQueue.Contains(groupKey))
            {
                // Remove from the queue
                List<string> newQueue = verificationQueue.Where(k => k != groupKey).ToList();
                verificationQueue.Clear();
                
                // Add the prioritized group at the front
                verificationQueue.Enqueue(groupKey);
                
                // Add the rest back
                foreach (string key in newQueue)
                {
                    verificationQueue.Enqueue(key);
                }
                
                // Update order numbers
                int position = 1;
                foreach (string key in verificationQueue)
                {
                    verificationOrder[key] = position++;
                }
            }
        }
        
        public Dictionary<string, float> GetVerificationProgress()
        {
            return verificationProgress;
        }
        
        public Dictionary<string, int> GetVerificationOrder()
        {
            return verificationOrder;
        }
        
        public string GetCurrentlyVerifying()
        {
            return currentlyVerifying;
        }
        
        public bool IsSignatureScanComplete()
        {
            return signatureScanComplete;
        }

        public FR2_FileCompare AddHead(List<string> files)
        {
            if (files.Count < 2) Debug.LogWarning("Something wrong ! head should not contains < 2 elements");

            var chunkList = new List<FR2_Chunk>();
            for (var i = 0; i < files.Count; i++)
            {
                chunkList.Add(new FR2_Chunk
                {
                    file = files[i],
                    buffer = new byte[FR2_Head.chunkSize]
                });
            }

            var file = new FileInfo(files[0]);
            int nChunk = Mathf.CeilToInt(file.Length / (float)FR2_Head.chunkSize);

            heads.Add(new FR2_Head
            {
                fileSize = file.Length,
                currentChunk = 0,
                nChunk = nChunk,
                chunkList = chunkList,
                groupKey = currentlyVerifying
            });

            nChunks += nChunk;

            return this;
        }

        private void ReadChunkAsync()
        {
            bool alive = ReadChunk();
            if (alive) 
            {
                if (nScaned % 8 == 0) ReportProgress();
                // Update verification progress
                if (currentlyVerifying != null && nChunks > 0)
                {
                    verificationProgress[currentlyVerifying] = (float)nScaned / nChunks;
                }
                return;
            }

            var update = false;
            for (int i = heads.Count - 1; i >= 0; i--)
            {
                FR2_Head h = heads[i];
                if (!h.isDead) continue;

                h.CloseChunk();
                heads.RemoveAt(i);
                if (h.chunkList.Count > 1)
                {
                    update = true;
                    deads.Add(h);
                }
            }

            if (update) Trigger(OnCompareUpdate);

            // Set verification as complete for current group
            if (currentlyVerifying != null)
            {
                verificationProgress[currentlyVerifying] = 1f;
            }

            if (cacheList.Count == 0)
            {
                foreach (FR2_Chunk item in HashChunksNotComplete)
                {
                    if (item.stream == null || !item.stream.CanRead) continue;
                    item.stream.Close();
                    item.stream = null;
                }

                HashChunksNotComplete.Clear();
                nScaned = nChunks;
                EditorApplication.update -= ReadChunkAsync;
                
                // Verification complete, final callback
                Finish();
            }
            else
            {
                // Continue with next group
                StartNextVerification();
            }
        }

        private void Trigger(Action<List<List<string>>> cb)
        {
            if (cb == null) return;

            cb(CurrentResult());
        }

        private bool ReadChunk()
        {
            var alive = false;

            for (var i = 0; i < heads.Count; i++)
            {
                FR2_Head h = heads[i];
                if (h.isDead)
                {
                    continue;
                }

                nScaned++;
                alive = true;
                h.ReadChunk();
                h.CompareChunk(heads);
                break;
            }

            return alive;
        }
    }
}
