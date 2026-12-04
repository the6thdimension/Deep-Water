# Find Reference 2 - FAQ and Troubleshooting

## Setup

**The first scan is slow. Is that normal?**
Yes. It happens once, and reads every asset. Later refreshes only process what changed. On very large projects (100 GB+), set **Asset refresh** to *Minimal* or *Manual* in *Project Settings > Find Reference 2 > General*.

**Should I commit `FR2_Cache.asset`?**
No. Add `**/FR2_Cache.asset*` to `.gitignore` (FR2 offers to do this). Every teammate builds their own cache. Settings, including the Ignore list, stay on each machine. To share them, use *Project Settings > Find Reference 2 > Advanced > Team defaults > Export* and commit `ProjectSettings/fr2-settings.asset`: teammates without local settings start from it.

**Which Unity versions are supported?**
Unity 2021.3 and newer, including Unity 6. FR2 is regularly updated for new Unity 6 releases.

## "Is it safe to delete?"

**FR2 says an asset is unused. Can I delete it?**
Usually yes, but check these things FR2 cannot see:

1. **Code that loads an asset by file path or name**: `File.ReadAllBytes("Assets/...")`, `AssetDatabase.LoadAssetAtPath` in build or editor scripts, custom loaders that look assets up by a string, paths stored in JSON or config files. Put the folder on the Ignore list (*Project Settings > Find Reference 2 > Cache*).
2. **Addressables / AssetBundles loaded at runtime by address or label.** FR2 shows groups and bundles in the *Addressables* tab. Check them.
3. **Assets used by other projects or packages** that import from this one.

You do **not** need to ignore `Resources`, `StreamingAssets`, `Plugins` or `Editor` folders: FR2 never lists assets in them as unused, because Unity includes them regardless of references.

Safest workflow: commit to version control, delete, run the game and your tests, then commit. FR2 also exports a backup package of the assets it deletes to `Library/FR2/` first. Merges, missing-script removal, Delete Empty Folders and the Organizer's moves do not create a backup, so commit before running them.

**Can I get my deleted assets back?**
Yes, for deleted assets: reimport the `.unitypackage` backup from `Library/FR2/` (Assets > Import Package > Custom Package), or revert in version control. Merges and missing-script removal have no undo: revert them in version control.

**Can I search live objects in Play mode?**
Yes. FR2 pauses in Play mode by default. Click **Enable** in the FR2 window, wait for the cache to become ready, then use the window menu > **Refresh** to scan the objects created at runtime. Scene results then include them, including objects in DontDestroyOnLoad.

**Why does a prefab variant keep an asset "used"?**
Prefab variants can keep stale override entries in their file that still mention an old asset. Unity reports these as references too. Open the variant, reset or remove the override, and re-scan.

## Results look wrong

**A reference I expected is missing.**
Click **Refresh** (window menu or *Assets > FR2 > Refresh*). With **Asset refresh = Auto**, FR2 notes changes even while its window is closed and refreshes them the next time you open it. Use **Manual** only if you want full control.

**The Scene panel says "not ready" or "results might be incomplete".**
The scene is still being scanned, or it changed since the last scan. Wait for the progress indicator, or press the refresh button in the Scene panel.

**It says "Selection too large".**
FR2 limits how many items it inspects at once to stay fast. Select fewer assets, or raise *Max Selection* in *Project Settings > Find Reference 2 > Advanced*.

**Uses and Used By show different things.**
They are opposites. *Uses* is what the selection depends on. *Used By* is what depends on the selection.

**Why does a texture show up as used by itself, or by its `.meta`?**
Fixed in v2.6.20. Update to the latest version.

## Panels

**Can I have more than one FR2 window?**
Yes. Window menu (three dots) > **Open Another Panel**. Each panel has its own tab, lock and grouping and they share one cache. See the Quick Start, "Use several panels at once".

**My lock disappeared.**
The lock is per panel and is cleared when Unity recompiles scripts or reloads the domain. Lock again after a recompile.

**Opening Window > Find Reference 2 again opened a second window. Is that a bug?**
No, that is how multi-panel works. Close the extra panel or dock it next to the first.

## Performance

**Unity feels slow while FR2 is open.**
Set **Asset refresh** to *Minimal* or *Manual*, and **Scene references** to *Manual* or *Off* (*Project Settings > Find Reference 2 > General*). You can also disable FR2 from the window menu (*Enable* toggle).

**Can I turn FR2 off temporarily?**
Yes: window menu (three dots) > **Enable**.

## Getting help

- Window menu (three dots) > **Help** for docs, the intro video, the forum and **Email Support**.
- **Reporting a problem?** Window menu (three dots) > **Copy Error Report**, then paste it into your email or forum post. It contains your OS, Unity and FR2 versions, cache size and asset counts, all FR2 settings and the latest FR2 warnings/errors. Home and project folders are replaced by placeholders and no asset contents are included.
