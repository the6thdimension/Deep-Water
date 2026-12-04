using UnityEditor;
using UnityEngine.SceneManagement;

namespace vietlabs.fr2
{
    // Instance ids survive a domain reload but not a reopened scene or a new editor session, which is exactly
    // the lifetime of SessionState. A reload with the scene still loaded resumes from this snapshot instead of
    // rescanning; the cache file (stable ids, objects with references only) serves every other load.
    internal partial class SceneCache2
    {
        private string SessionKey => "FR2.SceneCache2." + SceneGUID;

        private bool TryLoadSession(Scene scene)
        {
            string data = SessionState.GetString(SessionKey, null);
            if (string.IsNullOrEmpty(data)) return false;
            if (SessionState.GetString(SessionKey + ".scene", null) != $"{scene.handle}") return false;

            int[] scannedIds = SessionState.GetIntArray(SessionKey + ".ids", null);
            if (scannedIds == null) return false;

            ParsedCache parsed = ParseCache(data);
            if (parsed == null) return false;

            ApplyParsedCache(parsed);
            if (_isPartialCache || NeedsFullRefresh())
            {
                _goIDs.Clear();
                _isPartialCache = false;
                return false;
            }

            _scannedGOIDs.Clear();
            for (int i = 0; i < scannedIds.Length; i++)
                _scannedGOIDs.Add(RUNTIME_ID_FLAG | (uint)scannedIds[i]);

            FR2_LOG.Log($"SceneCache2: Resumed {SceneGUID} from session ({_goIDs.Count} GameObjects, {_scannedGOIDs.Count} scanned)");
            return true;
        }

        private void StoreSession(string data)
        {
            if (!_currentScene.IsValid()) return;

            var scannedIds = new int[_scannedGOIDs.Count];
            int index = 0;
            foreach (ulong id in _scannedGOIDs)
                scannedIds[index++] = (int)(uint)id;

            SessionState.SetString(SessionKey, data);
            SessionState.SetString(SessionKey + ".scene", $"{_currentScene.handle}");
            SessionState.SetIntArray(SessionKey + ".ids", scannedIds);
        }

        private void ClearSession()
        {
            SessionState.EraseString(SessionKey);
            SessionState.EraseString(SessionKey + ".scene");
            SessionState.EraseIntArray(SessionKey + ".ids");
        }
    }
}
