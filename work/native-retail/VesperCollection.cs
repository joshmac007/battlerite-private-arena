using System;
using System.IO;
using Gameplay.GameObjects;
using StunGUI;
using UnityEngine;

public sealed class VesperCollection : MonoBehaviour
{
    private float next;
    private int stage;
    private static VesperCollection instance;
    private static ChampionsCollectionViewBinding grid;
    private static ChampionTabsAbilitiesViewBinding abilities;
    private static ChampionTabsLoadoutsViewBinding loadouts;

    public static void Observe(ChampionTabsAbilitiesViewBinding binding) { if (instance != null) abilities = binding; }
    public static void Observe(ChampionTabsLoadoutsViewBinding binding) { if (instance != null) loadouts = binding; }

    public static void GridRendered(ChampionsCollectionView.Data data, ChampionsCollectionViewBinding binding)
    {
        if (instance == null || grid != null || data.Entries == null) return;
        foreach (var entry in data.Entries)
        {
            if (entry.ChampionID != 1937802501) continue;
            grid = binding;
            Debug.Log("Vesper appears in the native Collection grid. Entries: " + data.Entries.Count);
            return;
        }
    }

    public static void Register()
    {
        if (instance != null || Array.IndexOf(Environment.GetCommandLineArgs(), "-previewVesper") < 0) return;
        var root = new GameObject("Vesper collection preview");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<VesperCollection>();
        instance.next = Time.realtimeSinceStartup + 4;
        Application.runInBackground = true;
    }

    private void Update()
    {
        if (Time.realtimeSinceStartup < next) return;
        var parent = new SubTabParam { ParentLocation = ViewLocation.Collection, SubLocation = ViewLocation.ChampionsCollection };
        switch (++stage)
        {
            case 1:
                ViewManager.NavigateToLocation(ViewLayer.Default, ViewLocation.ChampionsCollection, null, parent);
                break;
            case 2:
                if (grid == null) { stage--; next = Time.realtimeSinceStartup + 1; return; }
                grid.ChampionClicked(1937802501);
                break;
            case 3:
                if (ShouldCapture()) Application.CaptureScreenshot("vesper-collection.png");
                break;
            case 4:
                ViewManager.NavigateToLocation(ViewLayer.Default, ViewLocation.ChampionTabsAbilities, 1937802501, parent);
                break;
            case 5:
                if (ShouldCapture()) Application.CaptureScreenshot("vesper-abilities.png");
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-showVesperMovement") < 0) enabled = false;
                break;
            case 6:
                if (abilities == null) { stage--; break; }
                abilities.SetSelectedAbility(new GameObjectTypeId(1937802504));
                break;
            case 7:
                if (ShouldCapture()) Application.CaptureScreenshot("vesper-echo-step.png");
                break;
            case 8:
                ViewManager.NavigateToLocation(ViewLayer.Default, ViewLocation.ChampionTabsLoadouts, 1937802501, parent);
                break;
            case 9:
                if (loadouts == null) { stage--; break; }
                loadouts.BrowseAllBattleritesClicked();
                break;
            case 10:
                if (ShouldCapture()) Application.CaptureScreenshot("vesper-battlerites.png");
                enabled = false;
                break;
        }
        next = Time.realtimeSinceStartup + 6;
    }

    static bool ShouldCapture()
    {
        return Array.IndexOf(Environment.GetCommandLineArgs(), "-captureVesper") >= 0;
    }
}
