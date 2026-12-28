using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class StreamerBotImportTests
{
    // Shaped like a real Streamer.bot export: meta, then data with actions, queues and commands.
    const string Export = """
    {
      "meta": { "name": "RedGear starter", "author": "RedGear" },
      "data": {
        "actions": [
          {
            "id": "a1", "name": "Death Counter", "group": "Games", "enabled": true, "queue": "q1",
            "alwaysRun": false, "randomAction": false, "concurrent": false, "excludeFromHistory": true,
            "triggers": [
              { "id": "t1", "type": 401, "enabled": true, "commandId": "c1" },
              { "id": "t2", "type": 101, "enabled": true },
              { "id": "t3", "type": 99804, "enabled": true },
              { "id": "t4", "type": 14004, "enabled": true }
            ],
            "subActions": [
              { "id": "s3", "type": 10, "index": 2, "enabled": true, "text": "Deaths: ~deaths~" },
              { "id": "s1", "type": 122, "index": 0, "enabled": true, "variableName": "deaths", "destination": 0, "source": 1, "value": "1", "persisted": true },
              { "id": "s2", "type": 1002, "index": 1, "enabled": true, "value": 0, "maxValue": 0, "random": false },
              { "id": "s4", "type": 120, "index": 3, "enabled": true, "input": "%rawInput%", "operation": 7, "value": "reset", "subActions": [
                  { "type": 99901, "subActions": [ { "type": 122, "variableName": "deaths", "destination": 0, "source": 0, "value": "0" }, { "type": 4, "actionId": "a2" } ] },
                  { "type": 99902, "subActions": [ { "type": 1020, "message": "not a reset" } ] }
              ] },
              { "id": "s5", "type": 1, "index": 4, "enabled": true, "soundFile": "C:\\sounds\\oof.wav", "volume": 0.5 }
            ]
          },
          {
            "id": "a2", "name": "Announce Reset", "group": "Games", "enabled": true,
            "triggers": [],
            "subActions": [ { "type": 10, "text": "Counter reset by %user%" }, { "type": 124 }, { "type": 10, "text": "never" } ]
          }
        ],
        "queues": [ { "id": "q1", "name": "Games", "blocking": true } ],
        "commands": [
          { "id": "c1", "name": "death", "enabled": true, "mode": 0, "location": 0, "command": "!death\r\n!d", "caseSensitive": false,
            "globalCooldown": 5, "userCooldown": 0, "ignoreBotAccount": true, "permittedUsers": [], "permittedGroups": [] }
        ],
        "timers": [ { "id": "tm1", "name": "Ads" } ]
      },
      "version": 23
    }
    """;

    [Fact]
    public void Import_string_round_trips_and_is_recognised()
    {
        var packed = StreamerBotImport.Pack(Export);
        Assert.StartsWith("U0JBRR", packed);
        Assert.True(StreamerBotImport.Looks(packed));
        Assert.True(StreamerBotImport.Looks(Export));
        Assert.False(StreamerBotImport.Looks("CUETRA1:abc"));
        Assert.Equal(Export.Trim(), StreamerBotImport.Unpack(packed));
        Assert.Throws<PackageException>(() => StreamerBotImport.Read("U0JBRRnot-base64!!"));
    }

    [Fact]
    public void Actions_become_recipes_and_what_does_not_map_is_flagged()
    {
        var p = StreamerBotImport.Read(StreamerBotImport.Pack(Export));
        Assert.Equal("RedGear starter", p.Name);
        var death = p.Recipes.Single(r => r.Id == "death-counter");

        Assert.Equal("Games", death.Group);
        Assert.Equal("Games", death.Queue);
        Assert.True(Assert.Single(p.Queues).Blocking);
        Assert.True(death.ExcludeFromHistory);
        Assert.Equal(5, death.Cooldown!.GlobalSeconds);

        Assert.Equal(3, death.Triggers.Count);
        var cmd = death.Triggers[0];
        Assert.Equal("!death", cmd.Command);
        Assert.Equal("c1", cmd.StreamerBotId);   // kept, so a script's CPH.EnableCommand("c1") still finds it
        // Follow and OBS Scene Changed are in Cuetra's trigger list, so they come over as real triggers.
        Assert.Equal(("twitch", "channel.follow"), (death.Triggers[1].Source, death.Triggers[1].Type));
        Assert.Equal(new[] { "!d" }, cmd.Aliases!.ToArray());

        // Order comes from index. Spotify triggers are not in Cuetra at all, so a turned-off note leads.
        Assert.Equal(new[] { "log", "global.add", "wait", "chat.send", "if", "log" }, death.Steps.Select(s => s.Kind).ToArray());
        Assert.False(death.Steps[0].Enabled);
        Assert.Contains("Spotify Connected", death.Steps[0].Arg("message"));
        Assert.Equal("Deaths: %global.deaths%", death.Steps[3].Arg("text"));

        var iff = death.Steps[4];
        Assert.Equal("equals", iff.Arg("op"));
        Assert.Equal(new[] { "global.set", "run" }, iff.Then!.Select(s => s.Kind).ToArray());
        Assert.Equal("announce-reset", iff.Then![1].Arg("recipe"));
        Assert.Equal("log", Assert.Single(iff.Else!).Kind);

        var sound = death.Steps[5];
        Assert.False(sound.Enabled);
        Assert.Contains("Core > Sounds > Play Sound", sound.Arg("message"));
        Assert.Contains("oof.wav", sound.Arg("message"));

        var note = p.NoteFor("Recipe", "death-counter")!;
        Assert.Contains("Spotify Connected", note);
        Assert.DoesNotContain("OBS Scene Changed", note);
        Assert.DoesNotContain("Follow", note);   // follows arrive live through Twitch EventSub
        Assert.Contains("Play Sound", note);
        Assert.Contains("timer", p.GeneralNote);
        Assert.Null(p.NoteFor("Recipe", "announce-reset"));
    }

    [Fact]
    public async Task Imported_recipes_run_like_they_did_in_Streamer_bot()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);

        // Without the 5 second cooldown, so the second command is not skipped.
        var p = StreamerBotImport.Read(StreamerBotImport.Pack(Export.Replace("\"globalCooldown\": 5", "\"globalCooldown\": 0")));
        var preview = Packages.Preview(host, p);
        Assert.All(preview, i => Assert.Null(i.Problem));
        Assert.Contains(preview, i => i.Id == "death-counter" && i.Note is not null);

        var result = Packages.Apply(host, p, replaceExisting: false);
        Assert.Equal(2, result.Added);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(Path.Combine(d.Paths.Recipes, GroupFiles.FileNameFor("Games"))));

        await host.Chat.IngestAsync(Make.Chat("alice", "!death"));
        await host.Runtime.DrainAsync();
        await host.Chat.IngestAsync(Make.Chat("bob", "!d reset"));
        await host.Runtime.DrainAsync();

        var said = twitch.Sent.Select(s => s.Text).ToList();
        Assert.Equal("Deaths: 1", said[0]);
        Assert.Contains("Counter reset by Bob", said);
        Assert.False(said.Contains("never"));
        Assert.Equal("0", host.Variables.GetGlobal("deaths")!.Value);

        // Importing again finds them as yours and keeps them unless you ask to replace.
        var again = Packages.Apply(host, p, replaceExisting: false);
        Assert.Equal(0, again.Added);
        Assert.Equal(2, again.Skipped);
    }

    [Fact]
    public void Unsupported_condition_keeps_its_steps_switched_off()
    {
        const string json = """
        { "actions": [ { "id": "x", "name": "Regex", "subActions": [
            { "type": 120, "input": "%message%", "operation": 3, "value": "^hi", "subActions": [
                { "type": 99901, "subActions": [ { "type": 10, "text": "hello" } ] } ] },
            { "type": 122, "variableName": "my.count", "destination": 1, "source": 2, "value": "3" }
        ] } ] }
        """;
        var r = Assert.Single(StreamerBotImport.Read(json).Recipes);
        Assert.Equal("group", r.Steps[0].Kind);
        Assert.False(r.Steps[0].Enabled);
        Assert.Contains("If/Else", r.Steps[0].Steps![0].Arg("message"));
        Assert.Equal("viewer.add", r.Steps[1].Kind);
        Assert.Equal("my.count", r.Steps[1].Arg("name"));
        Assert.Equal("-3", r.Steps[1].Arg("amount"));
    }

    [Fact]
    public void Twitch_pin_and_sub_counter_steps_come_over_and_ones_with_unknown_settings_stay_notes()
    {
        const string json = """
        { "actions": [ { "id": "x", "name": "Pins", "subActions": [
            { "type": 575, "index": 0 }, { "type": 578, "index": 1, "enabled": false }, { "type": 551, "index": 2 }, { "type": 509, "index": 3 },
            { "type": 577, "index": 4 }, { "type": 552, "index": 5 }, { "type": 573, "index": 6 }, { "type": 550, "index": 7 }
        ] } ] }
        """;
        var steps = Assert.Single(StreamerBotImport.Read(json).Recipes).Steps;
        Assert.Equal(new[] { "twitch.pin-get", "twitch.unpin", "twitch.sub-counter-get", "twitch.latest-subscriber" }, steps.Take(4).Select(s => s.Kind).ToArray());
        Assert.False(steps[1].Enabled);
        Assert.All(steps.Skip(4), s => { Assert.Equal("log", s.Kind); Assert.False(s.Enabled); Assert.Contains("Not imported from Streamer.bot: Twitch", s.Arg("message")); });
    }

    [Fact]
    public async Task Import_page_reads_a_pasted_Streamer_bot_string_and_a_file()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new ImportViewModel(session, ui);
            ui.Clipboard = StreamerBotImport.Pack(Export);
            page.PasteText.Execute(null);
            Assert.Null(page.Message);
            Assert.Equal("RedGear starter (from Streamer.bot)", page.PackageName);
            Assert.Contains("timer", page.PackageNote);
            var row = page.Rows.Single(r => r.Id == "death-counter");
            Assert.True(row.HasNote);
            Assert.Equal("New", row.Status);

            var file = Path.Combine(d.Paths.Root, "export.txt");
            File.WriteAllText(file, StreamerBotImport.Pack(Export));
            ui.NextOpenPath = file;
            page.OpenFile.Execute(null);
            Assert.Equal(2, page.Rows.Count);

            page.DoImport.Execute(null);
            Assert.StartsWith("Imported: 2 added", page.Message);
            Assert.NotNull(session.Host.Runtime.Find("announce-reset"));
        }
    }
}
