using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>The PNG Tuber page's avatars: the row under the title, the Avatar card and packs.</summary>
public sealed partial class PngTuberPage
{
    public static readonly IReadOnlyList<string> SwitchChoices = ["Cut", "Fade"];
    public static readonly IReadOnlyList<string> ShowChoices = ["Pop", "Fade", "Cut"];

    PngTuberService? _seen;
    string _avatarRow = "";
    PngPackSummary? _pack;

    PngTuberAvatars Avatars => _s.Host.PngTubers;

    void InitAvatars()
    {
        _seen = Tuber;
        AddAvatar = new RelayCommand(() =>
        {
            Flush();
            var (a, said) = Avatars.Add();
            Message = said;
            if (a is not null) Avatars.Switch(a, "page");
            AvatarsChanged();
            RaiseAvatar();
        });
        CopyAvatar = new RelayCommand(() =>
        {
            Flush();
            var (a, said) = Avatars.Copy(Tuber);
            Message = said;
            if (a is not null) Avatars.Switch(a, "page");
            AvatarsChanged();
        });
        DeleteAvatar = new RelayCommand(() =>
        {
            var a = Tuber;
            var ask = new ConfirmDialog("Delete avatar", $"Delete {a.Avatar.Name}, with its pictures, expressions and moves? Its folder goes to Backups, in Deleted, so you can put it back by hand.", "Delete");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
            Flush();
            Message = Avatars.Delete(a) ?? $"Deleted {a.Avatar.Name}. {Tuber.Avatar.Name} is on show now.";
            AvatarsChanged();
        }, () => Avatars.Count > 1);
        ExportPack = new RelayCommand(() =>
        {
            Flush();
            var file = _ui.PickSaveFile($"Save {Tuber.Avatar.Name} as a pack", $"Cuetra PNG Tuber pack (*{PngPack.Extension})|*{PngPack.Extension}", SafeFileName(Tuber.Avatar.Name) + PngPack.Extension);
            if (file is null) return;
            Message = Avatars.ExportPack(Tuber, file);
        });
        OpenPack = new RelayCommand(() =>
        {
            var file = _ui.PickOpenFile("Open a PNG Tuber pack", $"Cuetra PNG Tuber pack (*{PngPack.Extension})|*{PngPack.Extension}");
            if (file is null) return;
            ReadPack(file);
        });
        AddPack = new RelayCommand(() =>
        {
            if (_pack is not { } p) return;
            Flush();
            var (a, said) = Avatars.AddPack(p.File);
            Message = said;
            Pack = null;
            if (a is not null) Avatars.Switch(a, "page");
            AvatarsChanged();
        }, () => _pack is not null);
        ForgetPack = new RelayCommand(() => Pack = null, () => _pack is not null);
        CopyPinnedUrl = new RelayCommand(() =>
        {
            _ui.CopyText(PinnedUrl);
            Message = $"Copied {Tuber.Avatar.Name}'s own browser source. It always shows {Tuber.Avatar.Name}, so each avatar keeps its own spot in OBS. Set it to {SizeText}.";
        });
        CopyShownUrl = new RelayCommand(() =>
        {
            _ui.CopyText(Url);
            Message = $"Copied. This browser source shows whichever avatar is on show and switches when another comes on. Set it to {SizeText} in OBS.";
        });
        RebuildAvatars();
    }

    static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => bad.Contains(c) ? ' ' : c).ToArray()).Trim();
        return clean.Length == 0 ? "avatar" : clean;
    }

    /// <summary>Reads a pack, from the picker or dropped on the page, and shows what is in it.</summary>
    public void ReadPack(string file)
    {
        var (pack, said) = Avatars.ReadPack(file);
        Pack = pack;
        Message = said;
    }

    // ------------------------------------------------------------------ the row under the title

    public ObservableCollection<PngAvatarTile> AvatarTiles { get; } = new();
    public RelayCommand AddAvatar { get; private set; } = null!;
    public bool CanAddAvatar => Avatars.Count < PngTuberAvatars.MostAvatars;

    /// <summary>A tile was clicked: put that avatar on show, on stream too, and edit it.</summary>
    internal void PickAvatar(PngTuberService a)
    {
        if (a == Tuber) return;
        Flush();
        Avatars.Switch(a, "page");
        AvatarsChanged();
    }

    string? AvatarPicture(PngTuberService a)
    {
        var first = a.Avatar.Default().Id;
        var v = a.Avatar.AllParts().Select(x => x.Part.For(first, PngTuberService.Quiet) ?? x.Part.For(first, PngTuberService.Talking))
            .FirstOrDefault(x => x is { File.Length: > 0 });
        return v is { File.Length: > 0 } ? Path.Combine(a.AvatarFolder, v.File) : null;
    }

    void RebuildAvatars()
    {
        var shown = Tuber;
        var tiles = Avatars.All.Select(a => new PngAvatarTile(this, a, a.Avatar.Name, Avatars.HotkeyOf(a), AvatarPicture(a), a == shown) { IsHidden = !Avatars.IsVisible(a) }).ToList();
        var key = string.Join("|", tiles.Select(t => $"{t.Name}/{t.Hotkey}/{t.Picture}/{t.IsShown}/{t.IsHidden}"));
        if (key == _avatarRow) return;
        _avatarRow = key;
        AvatarTiles.Clear();
        foreach (var t in tiles) AvatarTiles.Add(t);
        Raise(nameof(CanAddAvatar));
    }

    /// <summary>The avatar list or the one on show changed: rebuild the row, and everything when another avatar is on show.</summary>
    void AvatarsChanged()
    {
        if (_seen != Tuber)
        {
            _seen = Tuber;
            // A new avatar: nothing picked on the old one means anything here.
            _picked = null;
            _editingMove = "";
            _pickedKey = null;
            _keyPart = null;
            _poses.Clear();
            _springs.Clear();
            _moveSeqSeen = -1;
            _lastShown = _lastPicked = _lastHidden = _lastMoves = "";
            _sources = -1;
            Raise(string.Empty);
            RefreshMics();
            RaiseExpressions();
            RaiseMoves();
            RaisePictures();
            _avatarRow = "";
            RaiseAvatar();
        }
        else Raise(nameof(OnStream));   // a hotkey or a recipe may have shown or hidden it
        RebuildAvatars();
    }

    // ------------------------------------------------------------------ the Avatar card

    public string AvatarTitle => $"Avatar: {Tuber.Avatar.Name}";

    public string AvatarName
    {
        get => Tuber.Avatar.Name;
        set
        {
            if ((value ?? "").Trim() == Tuber.Avatar.Name) return;
            Message = Avatars.Rename(Tuber, value) ?? $"Renamed to {Tuber.Avatar.Name}.";
            RaiseAvatar();
            RebuildAvatars();
        }
    }

    public string AvatarHotkey
    {
        get => Avatars.HotkeyOf(Tuber);
        set
        {
            var problem = Avatars.SetHotkey(Tuber, value);
            Message = problem ?? (string.IsNullOrWhiteSpace(value) ? $"{Tuber.Avatar.Name} has no hotkey now." : $"{Avatars.HotkeyOf(Tuber)} switches to {Tuber.Avatar.Name}, even while Cuetra is in the background.");
            RaiseAvatar();
            RebuildAvatars();
        }
    }

    public string SwitchHow
    {
        get => Avatars.SwitchOf(Tuber).How == PngTuberAvatars.Cut ? "Cut" : "Fade";
        set
        {
            if (value is null || value == SwitchHow) return;
            Message = Avatars.SetSwitch(Tuber, value.ToLowerInvariant());
            RaiseAvatar();
        }
    }

    public bool IsFade => Avatars.SwitchOf(Tuber).How == PngTuberAvatars.Fade;

    public double SwitchMs
    {
        get => Avatars.SwitchOf(Tuber).Ms;
        set
        {
            var ms = (int)Math.Round(Math.Clamp(value, 0, 2000) / 50) * 50;
            if (ms == Avatars.SwitchOf(Tuber).Ms) return;
            Avatars.SetSwitch(Tuber, null, ms);
            Raise(); Raise(nameof(SwitchMsText));
        }
    }

    public string SwitchMsText => Avatars.SwitchOf(Tuber).Ms.ToString(CultureInfo.InvariantCulture) + " ms";

    // ------------------------------------------------------------------ shown or hidden on stream

    /// <summary>On: this avatar shows in its browser sources. Off: they show nothing until it is turned back on.</summary>
    public bool OnStream
    {
        get => Avatars.IsVisible(Tuber);
        set
        {
            if (!Avatars.SetVisible(Tuber, value, "page")) return;
            Message = value ? $"{Tuber.Avatar.Name} is on stream again." : $"{Tuber.Avatar.Name} is hidden on stream. Turn On stream back on to show it.";
            RaiseShow();
            RebuildAvatars();
        }
    }

    public string ShowHow
    {
        get => Avatars.ShowOf(Tuber).How switch { PngTuberAvatars.Fade => "Fade", PngTuberAvatars.Cut => "Cut", _ => "Pop" };
        set
        {
            if (value is null || value == ShowHow) return;
            Message = Avatars.SetShowWith(Tuber, value.ToLowerInvariant());
            RaiseShow();
        }
    }

    public bool IsShowAnimated => Avatars.ShowOf(Tuber).How != PngTuberAvatars.Cut;

    public double ShowMs
    {
        get => Avatars.ShowOf(Tuber).Ms;
        set
        {
            var ms = (int)Math.Round(Math.Clamp(value, 0, 2000) / 50) * 50;
            if (ms == Avatars.ShowOf(Tuber).Ms) return;
            Avatars.SetShowWith(Tuber, null, ms);
            Raise(); Raise(nameof(ShowMsText));
        }
    }

    public string ShowMsText => Avatars.ShowOf(Tuber).Ms.ToString(CultureInfo.InvariantCulture) + " ms";

    public string ShowHotkey
    {
        get => Avatars.ShowHotkeyOf(Tuber);
        set
        {
            var problem = Avatars.SetShowHotkey(Tuber, value);
            Message = problem ?? (string.IsNullOrWhiteSpace(value) ? $"{Tuber.Avatar.Name} has no show and hide hotkey now." : $"{Avatars.ShowHotkeyOf(Tuber)} shows and hides {Tuber.Avatar.Name}, even while Cuetra is in the background.");
            RaiseShow();
        }
    }

    void RaiseShow()
    {
        Raise(nameof(OnStream)); Raise(nameof(ShowHow)); Raise(nameof(IsShowAnimated)); Raise(nameof(ShowMs)); Raise(nameof(ShowMsText)); Raise(nameof(ShowHotkey));
    }

    public RelayCommand CopyAvatar { get; private set; } = null!;
    public RelayCommand DeleteAvatar { get; private set; } = null!;
    public RelayCommand ExportPack { get; private set; } = null!;
    public RelayCommand CopyPinnedUrl { get; private set; } = null!;

    /// <summary>A browser source that always shows this avatar, whichever is on show.</summary>
    public RelayCommand CopyShownUrl { get; private set; } = null!;

    /// <summary>
    /// This avatar's own browser source, by its folder, so renaming the avatar keeps the link working
    /// and other avatars never show in its spot.
    /// </summary>
    public string PinnedUrl => Url + "?avatar=" + Uri.EscapeDataString(Path.GetFileName(Tuber.AvatarFolder));

    void RaiseAvatar()
    {
        Raise(nameof(AvatarTitle)); Raise(nameof(AvatarName)); Raise(nameof(AvatarHotkey)); Raise(nameof(SwitchHow)); Raise(nameof(IsFade));
        Raise(nameof(SwitchMs)); Raise(nameof(SwitchMsText)); Raise(nameof(PinnedUrl)); Raise(nameof(CanAddAvatar));
        RaiseShow();
        DeleteAvatar.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ packs

    public RelayCommand OpenPack { get; private set; } = null!;
    public RelayCommand AddPack { get; private set; } = null!;
    public RelayCommand ForgetPack { get; private set; } = null!;

    /// <summary>The pack opened last, not added yet. Null when there is none.</summary>
    public PngPackSummary? Pack
    {
        get => _pack;
        private set
        {
            _pack = value;
            Raise(); Raise(nameof(HasPack)); Raise(nameof(PackFile)); Raise(nameof(PackText));
            AddPack.NotifyCanExecuteChanged(); ForgetPack.NotifyCanExecuteChanged();
        }
    }

    public bool HasPack => _pack is not null;
    public string PackFile => _pack is null ? "" : Path.GetFileName(_pack.File);
    public string PackText => _pack is null ? "" : $"{_pack.Name}: {_pack.Text}";
}

/// <summary>One avatar in the row under the PNG Tuber title: its picture, name and hotkey.</summary>
public sealed class PngAvatarTile
{
    internal PngAvatarTile(PngTuberPage page, PngTuberService avatar, string name, string hotkey, string? picture, bool shown)
    {
        Name = name;
        Hotkey = hotkey;
        Picture = picture;
        IsShown = shown;
        Pick = new RelayCommand(() => page.PickAvatar(avatar));
    }

    public string Name { get; }
    public string Hotkey { get; }
    public bool HasHotkey => Hotkey.Length > 0;
    /// <summary>Hidden on stream: the tile is dimmed.</summary>
    public bool IsHidden { get; init; }
    public string? Picture { get; }
    public bool HasNoPicture => Picture is null;
    public bool IsShown { get; }
    public string Tip => (IsShown ? $"{Name} is on show now." : $"Switch to {Name}, on stream too.") + (HasHotkey ? $" Hotkey {Hotkey}." : "");
    public RelayCommand Pick { get; }
}
