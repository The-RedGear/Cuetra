using System.Text.Json.Nodes;
using Cuetra.Core.Mods;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The media, tabs, list, search and choice parts a mod page can have, as Cuetra reads them.</summary>
public class ModPageBlocksTests
{
    static ModPage Parse(string json) => ModPage.Parse(JsonNode.Parse(json)!.AsObject(), "Fallback");

    static string Problem(string json) => Assert.Throws<ModProblem>(() => Parse(json)).Message;

    [Fact]
    public void Media_tabs_lists_search_and_choices_are_read()
    {
        var page = Parse("""
            { "refresh": 4, "blocks": [
              { "type": "media", "name": "Feel It", "subtitle": "Ada", "detail": "Moods", "image": "https://i.scdn.co/image/big",
                "link": "https://open.spotify.com/track/t1", "at": 65000, "length": 200000, "running": true, "seek": "seek",
                "controls": [ { "id": "toggle", "label": "Pause", "icon": "PAUSE", "primary": true }, { "id": "shuffle", "label": "Shuffle", "icon": "shuffle", "active": true } ],
                "slider": { "id": "volume", "label": "Volume", "value": 140, "icon": "volume" },
                "choice": { "id": "device", "label": "Play on", "choices": ["Desk PC", "Phone"], "value": "Phone" } },
              { "type": "tabs", "id": "tab", "selected": "nope", "tabs": [ { "id": "queue", "label": "Up next" }, { "id": "search", "label": "Search" } ] },
              { "type": "list", "items": [ { "name": "Second Song", "subtitle": "Cy", "detail": "3:20", "image": "file:///C:/secret.png", "current": true,
                  "buttons": [ { "id": "play", "label": "Play", "arg": "spotify:track:t2", "icon": "play" } ] } ] },
              { "type": "search", "value": "lofi", "hint": "Search songs", "submit": { "id": "search", "label": "Search" },
                "choice": { "id": "kind", "label": "What", "choices": ["Songs", "Albums"] } },
              { "type": "choice", "title": "Device", "choice": { "id": "device", "choices": ["A"] } }
            ] }
            """);

        Assert.Equal(4, page.Refresh);
        var media = Assert.IsType<ModMediaBlock>(page.Blocks[0]);
        Assert.Equal(("Feel It", "Ada", "Moods"), (media.Name, media.Subtitle, media.Detail));
        Assert.Equal("https://i.scdn.co/image/big", media.Image);
        Assert.Equal((65000L, 200000L, true, "seek"), (media.AtMs, media.LengthMs, media.Running, media.SeekId));
        Assert.Equal("pause", media.Controls[0].Icon);
        Assert.True(media.Controls[1].Active);
        Assert.Equal(100, media.Slider!.Value);   // kept inside 0 to 100
        Assert.Equal("Phone", media.Choice!.Value);

        // A tab that does not exist falls back to the first.
        Assert.Equal("queue", Assert.IsType<ModTabsBlock>(page.Blocks[1]).Selected);

        // Pictures and links are web addresses only, never a file on this PC.
        var item = Assert.Single(Assert.IsType<ModListBlock>(page.Blocks[2]).Items);
        Assert.Null(item.Image);
        Assert.True(item.Current);
        Assert.Equal("spotify:track:t2", item.Buttons[0].Arg);

        var search = Assert.IsType<ModSearchBlock>(page.Blocks[3]);
        Assert.Equal(("words", "lofi", "kind"), (search.Name, search.Value, search.Choice!.Id));
        Assert.Equal("Device", Assert.IsType<ModChoiceBlock>(page.Blocks[4]).Title);

        Assert.Equal(ModPage.MaxRefresh, Parse("""{ "refresh": 99999 }""").Refresh);
        Assert.Null(Parse("""{ "refresh": 0 }""").Refresh);
    }

    [Fact]
    public void A_duration_box_shows_the_biggest_unit_that_fits_and_sends_back_seconds()
    {
        var page = Parse("""
            { "blocks": [ { "type": "form", "submit": { "id": "f" }, "fields": [
              { "name": "gone", "label": "Gone after", "type": "duration", "value": "172800", "choices": ["days", "hours"] },
              { "name": "lasts", "label": "Lasts", "type": "duration", "value": "720" },
              { "name": "empty", "label": "Empty", "type": "duration" } ] } ] }
            """);
        var fields = page.Blocks.OfType<ModFormBlock>().Single().Fields;
        // Units come in size order whatever order the mod gave them; none given means minutes and hours.
        Assert.Equal(new[] { "hours", "days" }, fields[0].Choices);
        Assert.Equal(new[] { "minutes", "hours" }, fields[1].Choices);

        var gone = new ModFieldView(fields[0]);
        Assert.True(gone.IsDuration);
        Assert.False(gone.IsText);
        Assert.Equal(("2", 1), (gone.Value, gone.UnitIndex));
        Assert.Equal(new[] { "Hours", "Days" }, gone.UnitLabels);
        Assert.Equal("172800", gone.Result);
        gone.UnitIndex = 0;
        gone.Value = "36";
        Assert.Equal("129600", gone.Result);
        gone.Value = "soon";
        Assert.Equal("soon", gone.Result);   // the mod gets what was typed and says what is wrong

        var lasts = new ModFieldView(fields[1]);
        Assert.Equal(("12", 0), (lasts.Value, lasts.UnitIndex));
        Assert.True(gone.HasUnitChoice);
        var oneUnit = new ModFieldView(Parse("""{ "blocks": [ { "type": "form", "submit": { "id": "f" }, "fields": [ { "name": "m", "type": "duration", "value": "600", "choices": ["minutes"] } ] } ] }""").Blocks.OfType<ModFormBlock>().Single().Fields[0]);
        Assert.Equal((false, "minutes", "10"), (oneUnit.HasUnitChoice, oneUnit.UnitText, oneUnit.Value));   // 720 seconds is 12 minutes, not 0.2 hours
        Assert.Equal(("", 0), (new ModFieldView(fields[2]).Value, new ModFieldView(fields[2]).UnitIndex));

        Assert.Contains("offers the unit \"weeks\"", Problem("""{ "blocks": [ { "type": "form", "submit": { "id": "f" }, "fields": [ { "name": "x", "type": "duration", "choices": ["weeks"] } ] } ] }"""));
    }

    [Fact]
    public void Mistakes_name_the_part_that_is_wrong()
    {
        Assert.Contains("the icon \"rocket\"", Problem("""{ "blocks": [ { "type": "buttons", "items": [ { "id": "go", "icon": "rocket" } ] } ] }"""));
        Assert.Contains("Its max must be more than its min", Problem("""{ "blocks": [ { "type": "media", "name": "x", "slider": { "id": "v", "min": 5, "max": 5 } } ] }"""));
        Assert.Contains("have no tabs", Problem("""{ "blocks": [ { "type": "tabs", "id": "t", "tabs": [] } ] }"""));
        Assert.Contains("Use text, stats, table, form, buttons, media, tabs, list, search or choice", Problem("""{ "blocks": [ { "type": "video" } ] }"""));
    }

    [Fact]
    public void Every_icon_a_mod_may_use_has_a_picture()
    {
        foreach (var name in ModIcons.Names) Assert.NotNull(Cuetra.Presentation.ModIconGlyphs.For(name));
    }

    [Fact]
    public void A_long_list_shows_its_first_rows_and_more_on_each_press_and_a_refresh_keeps_them_open()
    {
        static ModListBlock Block(int count, string prefix = "Mix ") =>
            new("Playlists", Enumerable.Range(1, count).Select(n => new ModItem(prefix + n, null, null, null, Array.Empty<ModButton>(), false)).ToList(), "None yet.");
        static IReadOnlyList<ModItemView> Rows(ModListBlock b) => b.Items.Select(i => new ModItemView(i.Name, i.Subtitle, i.Detail, i.Image, Array.Empty<ModButtonView>(), i.Current)).ToList();

        var list = new ModListView("Playlists", Rows(Block(60)), "None yet.", Rows);
        Assert.Equal(25, list.Shown.Count);
        Assert.True(list.HasMore);
        Assert.Equal("Show 25 more of 35", list.MoreText);
        list.ShowMore.Execute(null);
        Assert.Equal(50, list.Shown.Count);
        Assert.Equal("Show the last 10", list.MoreText);

        // A refresh with new rows keeps 50 open.
        Assert.True(list.Update(Block(70, "List ")));
        Assert.Equal(50, list.Shown.Count);
        Assert.Equal("List 1", list.Shown[0].Name);
        list.ShowMore.Execute(null);
        Assert.Equal(70, list.Shown.Count);
        Assert.False(list.HasMore);

        // A short list shows every row and no button.
        var small = new ModListView(null, Rows(Block(3)), "None yet.", Rows);
        Assert.Equal(3, small.Shown.Count);
        Assert.False(small.HasMore);
    }

    [Fact]
    public void A_side_panel_is_read_apart_from_the_main_blocks()
    {
        var page = Parse("""
            { "blocks": [ { "type": "table", "title": "Vouchers", "columns": ["Viewer"] } ],
              "side": { "title": "Prize pool", "text": "What can be won.", "blocks": [
                { "type": "table", "title": "Prizes", "columns": ["Prize", "Chance"], "rows": [ { "cells": ["Command: !spin", "50%"] } ] },
                { "type": "form", "title": "Add a prize", "fields": [ { "name": "what", "type": "choice", "choices": ["Command: !spin"] } ], "submit": { "id": "pool-add" } } ] } }
            """);

        Assert.IsType<ModTableBlock>(Assert.Single(page.Blocks));
        Assert.NotNull(page.Side);
        Assert.Equal(("Prize pool", "What can be won."), (page.Side!.Title, page.Side.Text));
        Assert.Equal("Prizes", Assert.IsType<ModTableBlock>(page.Side.Blocks[0]).Title);
        Assert.Equal("pool-add", Assert.IsType<ModFormBlock>(page.Side.Blocks[1]).Submit.Id);

        // No side, or an empty one, keeps the page one column.
        Assert.Null(Parse("""{ "blocks": [] }""").Side);
        Assert.Null(Parse("""{ "side": { "title": "Nothing", "blocks": [] } }""").Side);

        // A broken part names the side panel, so the mod maker knows where to look.
        Assert.Contains("side panel part 1", Problem("""{ "side": { "blocks": [ { "type": "wheel" } ] } }"""));
        Assert.Contains("side panel is not an object", Problem("""{ "side": "right" }"""));
    }
}
