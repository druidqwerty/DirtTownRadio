namespace DirtRadio;

internal enum OsdText { Track, Action, Plain }
internal readonly record struct AirTime(int Position, int Duration, string Station);

// The only place where cards cross into the overlay. Unknown cards default to private.
internal sealed record OsdEvent(string Title, string Subtitle, int? VolumePercent = null, bool Muted = false,
    bool Warning = false, OsdText TextKind = OsdText.Track, AirTime? Progress = null)
{
    public OsdEvent ForDisplay(bool hideTitles) => !hideTitles || TextKind == OsdText.Plain ? this : this with {
        Title = TextKind == OsdText.Action ? Title : "Dirt Town Radio",
        Subtitle = "Название и исполнитель скрыты"
    };
}

internal sealed partial class Radio
{
    private readonly DriveDial dial = new();
    public SessionBookmarks Bookmarks { get; } = new();
    public bool HoldingDuck { get; private set; }
    public bool Attenuated => Ducked || HoldingDuck;

    // Independent of the latched mute/duck buttons and the saved volume. No microphone input.
    public void SetHoldDuck(bool held)
    {
        held &= Enabled && GameFocused;
        if (HoldingDuck == held) return;
        HoldingDuck = held;
        UpdateVolumeSeamless();
        if (held) EmitOsd("Рация", "Тише, пока держите клавишу", EffectiveVolume, Muted, kind: OsdText.Plain);
    }

    private DialTarget? LiveTrack => Enabled && HasFreshFrame && Ready && !AuthRequired && !Paused &&
        (IsHost || (IsGuest && HasHostProgram && !NeedsGuestConfirmation)) ? dial.Current(Now) : null;
    public DialTarget? SeekTarget => LiveTrack is { IsLeader: true } target ? target : null;
    public bool CanBookmark => LiveTrack.HasValue;
    public bool Bookmarked => LiveTrack is { } t && Bookmarks.Contains(t.Id, t.Album);
    public bool CanReplayHistory => Enabled && IsHost && HasFreshFrame && Ready && !AuthRequired &&
        (InVehicle || (role == Role.Host && (SeatedListeners > 0 || hasListeners)));
    private bool hasListeners;

    public void ToggleBookmark()
    {
        if (LiveTrack is not { } track || history.Count == 0 || history[^1].Id != track.Id || history[^1].Album != track.Album) {
            EmitOsd("Закладка недоступна", "Дождитесь воспроизведения трека", kind: OsdText.Plain);
            return;
        }
        bool added = Bookmarks.Toggle(history[^1]);
        EmitOsd(added ? $"В закладках • {Bookmarks.Count}/{SessionBookmarks.Capacity}" : "Закладка снята", DisplayTitle);
    }

    public void RequestSeek(DialTarget drawn, int position)
    {
        if (SeekTarget != drawn || !dial.Request(drawn, position, Now)) return;
        nextRead = 0;
    }

    public void ShowNowPlaying()
    {
        if (LiveTrack is not { } track) {
            string line = !HasFreshFrame ? "Жду кадр игры" : AuthRequired ? "Войдите в Яндекс Музыку" :
                NeedsGuestConfirmation ? "Подтвердите подписку в пульте" : Paused ? "Эфир на паузе" :
                !InVehicle ? "Вне машины" : IsGuest && !HasHostProgram ? "Жду эфир хоста" : "Жду воспроизведение";
            EmitOsd("Dirt Town Radio", line, EffectiveVolume, Muted, kind: OsdText.Plain);
            return;
        }
        string source = role switch {
            Role.Host => $"ХОСТ   /   ГОСТЕЙ В МАШИНАХ: {SeatedListeners}",
            Role.Guest => $"ГОСТЬ   /   RTT {RttMs} мс",
            _ => "ОДИН ИГРОК"
        };
        string volumeLabel = !InVehicle || EffectiveMuted || EffectiveVolume == 0 || player?.Muted != false ? "ТИХО" : $"{EffectiveVolume} %";
        string stationLabel = $"{source}   ·   {volumeLabel}" + (Bookmarked ? "   ★" : "");
        EmitOsd(Title, string.IsNullOrEmpty(Artist) ? "В эфире" : Artist, kind: OsdText.Track,
            progress: new AirTime(TrackPositionMs, track.Duration, stationLabel));
    }
}
