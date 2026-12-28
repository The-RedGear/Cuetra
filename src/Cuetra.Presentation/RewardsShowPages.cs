namespace Cuetra.Presentation;

/// <summary>Rewards > Modes: create modes and scenes, pick the ones this show is using, and see the Twitch game.</summary>
public sealed class RewardsModesPage : PageViewModel, IPageMenu
{
    public RewardsModesPage(RewardsPage rewards)
    {
        Rewards = rewards;
        rewards.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RewardsPage.ModeChips) or nameof(RewardsPage.SceneChips) or nameof(RewardsPage.NewModeText)
                or nameof(RewardsPage.NewSceneText) or nameof(RewardsPage.Mode) or nameof(RewardsPage.Scene) or nameof(RewardsPage.HasScene)
                or nameof(RewardsPage.GameLine) or nameof(RewardsPage.GameHint) or nameof(RewardsPage.HeldLine)
                or nameof(RewardsPage.TwitchLine) or nameof(RewardsPage.TwitchConnected) or nameof(RewardsPage.Note) or nameof(RewardsPage.HasNote))
                Raise(e.PropertyName);
        };
    }

    public RewardsPage Rewards { get; }
    public override string Title => "Modes";
    public override string? Subtitle => "Create modes and scenes, then pick the ones this show is using. The Twitch game is detected here.";

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New mode...", () => Rewards.NewMode.Execute(null), Glyphs.Add),
        MenuEntry.Do("New scene...", () => Rewards.NewScene.Execute(null), Glyphs.Add),
        MenuEntry.Do("Sync with Twitch", () => Rewards.Sync.Execute(null), Glyphs.Twitch),
    };
}

/// <summary>Rewards > Tags: create tags, rename or remove them, and switch Auto, Off or On.</summary>
public sealed class RewardsTagsPage : PageViewModel, IPageMenu
{
    public RewardsTagsPage(RewardsPage rewards)
    {
        Rewards = rewards;
        rewards.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RewardsPage.TagRows) or nameof(RewardsPage.HasTags) or nameof(RewardsPage.NewTagText)
                or nameof(RewardsPage.Note) or nameof(RewardsPage.HasNote))
                Raise(e.PropertyName);
        };
    }

    public RewardsPage Rewards { get; }
    public override string Title => "Tags";
    public override string? Subtitle => "Create tags, rename or remove them, and switch Auto, Off, or On. Rewards pick these tags in the editor.";

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New tag...", () => Rewards.NewTag.Execute(null), Glyphs.Add),
    };
}
