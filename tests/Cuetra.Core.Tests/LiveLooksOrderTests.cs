using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tests;

/// <summary>Live remembers the order scenes and audio inputs were dragged into.</summary>
public class LiveLooksOrderTests
{
    [Fact]
    public void A_dragged_order_is_saved_and_new_names_keep_the_apps_order_after_it()
    {
        using var d = new TempUserData();
        var path = Path.Combine(d.Paths.Live, "main.json");
        var looks = new LiveLooks(path, new ActivityLog());
        string[] app = ["Mic", "Desktop", "Music", "Alerts"];
        Assert.Equal(app, looks.SortAudio(app));

        looks.MoveAudio("Alerts", "Mic", after: false, looks.SortAudio(app));
        Assert.Equal(new[] { "Alerts", "Mic", "Desktop", "Music" }, looks.SortAudio(app));

        // Read again from the file, with a new input the app added since.
        var again = new LiveLooks(path, new ActivityLog());
        Assert.Equal(new[] { "Alerts", "Mic", "Desktop", "Music", "Camera" }, again.SortAudio(app.Append("Camera")));
        Assert.Equal(new[] { "A", "B" }, again.SortScenes(["A", "B"]));   // scenes keep their own order

        // An input that left the app keeps its place for when it comes back.
        Assert.Equal(new[] { "Alerts", "Music" }, again.SortAudio(["Music", "Alerts"]));
        Assert.Throws<ArgumentException>(() => again.MoveAudio("Mic", "Gone", true, ["Mic"]));
    }

    [Fact]
    public void An_unreadable_file_is_not_written_over_by_a_drag()
    {
        using var d = new TempUserData();
        Directory.CreateDirectory(d.Paths.Live);
        var path = Path.Combine(d.Paths.Live, "main.json");
        File.WriteAllText(path, "{ not json");
        var activity = new ActivityLog();
        var looks = new LiveLooks(path, activity);
        Assert.Throws<InvalidOperationException>(() => looks.MoveAudio("A", "B", false, ["A", "B"]));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }
}
