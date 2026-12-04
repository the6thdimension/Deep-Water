# Find Reference 2 - Quick Start (5 minutes)

Find Reference 2 (FR2) answers one question about every asset in your Unity project:
**"What is connected to this?"**

- **What uses this asset?** (what breaks if I change or delete it)
- **What does this asset use?** (its dependencies)
- **What is not used at all?** (what can I clean up)
- **Do I have duplicates?** (same file, different name or folder)

You do not need to understand GUIDs, YAML or the AssetDatabase to use it.

---

## 1. Open it and run the first scan (one time)

1. Menu: **Window > Find Reference 2**.
2. Click **Scan project**. The first scan takes a few minutes on large projects. After that, FR2 only updates what changed, so results appear instantly.

Tip: if your project uses Git, FR2 offers to add its cache file to `.gitignore`. Click **Apply**. The cache is regenerated per machine and should not be committed.

## 2. Job 1 - "Who uses this asset?" (the most common use)

1. In the **Project** window, click any asset (a texture, material, prefab...).
2. In the FR2 window, open the **Used By** tab.

You now see every asset and scene object that depends on it. If the list is empty, nothing references the asset.

Also try:

- **Uses** tab: the assets your selection depends on (for example a prefab's materials and textures).
- **Usage numbers in the Project window**: a small badge next to each asset shows how many things use it. Change how it is drawn in *Edit > Project Settings > Find Reference 2 > General > Usage Count*.
- **Scene objects**: select a GameObject in the Hierarchy to see which components reference it (Scene panel).
- **Lock** (padlock button): freeze the current selection so you can click around the Project without FR2 changing its results.

## 3. Job 2 - "What can I safely delete?"

1. Click the **toolbox icon** at the bottom right of the FR2 window to switch to **Tools**.
2. Open the **Unused** tab. FR2 lists assets that nothing references.
3. Review the list. Anything you want to keep safe can be excluded first with the **Ignore** list (*Project Settings > Find Reference 2 > Cache*).
4. Click **DELETE ASSETS**.

**Safety net:** before deleting, FR2 exports the assets to a backup `.unitypackage` in `Library/FR2/`. Reimport it to get them back.

**Know the limits.** FR2 reads references stored in your assets. It cannot see an asset that your *code* loads by file path or name from outside the folders above:

- `File.ReadAllBytes("Assets/.../Name.png")`, or `AssetDatabase.LoadAssetAtPath` in a build or editor script
- Custom loaders and bundles that look assets up by a string
- Assets referenced only by a path in a JSON or config file

Such an asset can look "unused" and still be needed. Put its folder on the **Ignore** list, and run your game once before committing a big cleanup. See the [FAQ](FR2_FAQ.md).

## 3b. What about *"In Build"*?

The **In Build** tab lists everything reachable from the scenes enabled in Build Settings. Use it to see what actually ships in your game.

## 4. Job 3 - "Do I have duplicates?"

1. In **Tools**, open the **Duplicate** tab and click **Scan**.
2. FR2 finds files with identical content, even if they were renamed or buried in subfolders.
3. For each group, pick the copy to keep, then click **M** (Merge). Every reference to the other copies is redirected to the one you kept.

**Merging cannot be undone with Ctrl+Z.** Commit your project (or make a backup) first.

## 5. Power tip: use several panels at once

FR2 can open as many windows as you like. Open another one from the FR2 window menu (three dots) > **Open Another Panel**, or run **Window > Find Reference 2** again, and dock them side by side.

Every panel keeps its **own** tab, lock and grouping, and all panels share the same cache, so a second panel costs almost nothing. Ideas:

| Panel A | Panel B | Why |
|---|---|---|
| **Used By**, locked on one asset (padlock) | **Uses**, following your selection | See what depends on an asset while you browse what other assets depend on |
| **Used By** | **Unused** or **Duplicate** tool | Check who uses an asset before you delete or merge it |
| **Uses** for a scene or prefab | **In Build** | Compare what a scene needs against what ships |
| **Used By** for asset 1 (locked) | **Used By** for asset 2 (locked) | Compare two assets side by side |

The lock is per panel and is reset when scripts recompile. Tab, grouping and tool choices are remembered with the window layout.

## 6. Where the settings live

*Edit > Project Settings > Find Reference 2* (or the gear icon at the bottom of the FR2 window).
The defaults suit most projects. The one you may want to change on a very large project is **Asset refresh**:

| Mode | What it does |
|---|---|
| Always | Tracks and refreshes in the background, even with the FR2 window closed |
| **Auto (default)** | Tracks changes; refreshes while the FR2 window is open and when it is opened |
| Minimal | Tracks changes; refreshes only when the FR2 window is open and has focus |
| Manual | Never tracks changes. Click **Refresh** yourself |

**Scene references** (same page) has its own mode:

| Mode | What it does |
|---|---|
| Always | Keeps scene results up to date as you edit |
| **Auto (default)** | Refreshes when you return to the FR2 window |
| Manual | Refreshes only when you press the refresh button in the Scene panel |
| Off | Scene references are not tracked |

## 7. Words you will see

| Word | Meaning |
|---|---|
| **Uses** | Assets that the selection depends on |
| **Used By** | Assets / scene objects that depend on the selection |
| **Cache** | FR2's saved map of all references. Built on the first scan, kept in `Assets/FR2_Cache.asset` |
| **Scan / Refresh** | Scan builds the cache. Refresh updates it after changes |
| **Scope** | Limit results to one folder (drag a folder onto the panel title) |
| **Ignore** | Assets or folders FR2 should skip |
| **GUID** | The unique ID Unity stores in every `.meta` file. References between assets point to GUIDs |
| **Merge** | Replace duplicates with one asset and fix all references |

## Next

- Something not working? [FAQ and troubleshooting](FR2_FAQ.md)
- Online docs and videos: use **window menu (three dots) > Help** inside the FR2 window.
