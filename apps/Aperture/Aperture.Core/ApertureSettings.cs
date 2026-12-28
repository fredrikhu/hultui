using System.Text.Json.Serialization;
using HultUI.Core.Platform;
using HultUI.Core.Storage;

namespace Aperture.Core;

/// <summary>One server Aperture has been signed into. <b>No token lives here</b> — the
/// settings file carries who and where, the OS credential store carries the secret under
/// <see cref="ApertureSettings.CredentialService"/>.</summary>
public sealed class ServerAccountData
{
    /// <summary>The address that answered, normalized: <c>http://jellyfin.home:8096</c>.</summary>
    public string Address { get; set; } = "";
    /// <summary>The server's own id — the key everything joins on, so a server that moves
    /// to a new address is still recognised as itself.</summary>
    public string ServerId { get; set; } = "";
    public string ServerName { get; set; } = "";
    public string Version { get; set; } = "";
    public string UserId { get; set; } = "";
    public string UserName { get; set; } = "";
    public string? UserImageTag { get; set; }
    public DateTimeOffset SignedInAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }

    public ServerInfo ToServerInfo() => new(Address, ServerName, Version, ServerId);
}

/// <summary>How a request server was signed into, which decides what the secret in the
/// credential store is.</summary>
public enum RequestServerAuth
{
    /// <summary>The user's own Jellyfin account: the secret is the session cookie the
    /// request server handed back, and it acts as that user with that user's quota.</summary>
    Session,
    /// <summary>The server's API key from its settings page. It acts as the administrator
    /// unless a user is named, which is why <see cref="RequestServerAccountData.UserId"/>
    /// is kept beside it.</summary>
    ApiKey,
}

/// <summary>
/// The request server (Jellyseerr, or Seerr — its successor, same API) paired with a Jellyfin
/// server. <b>No secret lives here</b>: the session cookie or API key is in the credential
/// store under <see cref="ApertureSettings.RequestCredentialService"/>, keyed by the
/// Jellyfin server id — a request server is only ever used alongside the library it fills.
/// </summary>
public sealed class RequestServerAccountData
{
    /// <summary>The Jellyfin server this pairs with.</summary>
    public string JellyfinServerId { get; set; } = "";
    /// <summary>The address that answered, normalized: <c>http://jellyseerr.home:5055</c>.</summary>
    public string Address { get; set; } = "";
    public RequestServerAuth Auth { get; set; }
    /// <summary>The request server's own user id — who requests are made as.</summary>
    public int UserId { get; set; }
    public string UserName { get; set; } = "";
    public DateTimeOffset SignedInAt { get; set; }

    /// <summary>Requests of this user's already known to have arrived, by request id — so
    /// "it's in your library" is said once per request, not once per launch. Null until the
    /// first look, which records what is there without announcing any of it.</summary>
    public List<int>? SeenAvailable { get; set; }

    /// <summary>This user's own problem reports as they last read them here, by issue id —
    /// so an answer or a resolve since then shows as news. Null until the first look, which
    /// records what is there without calling any of it new.</summary>
    public List<SeenIssue>? SeenIssues { get; set; }
}

/// <summary>A report as its reporter last read it: how many messages, and whether resolved.</summary>
public sealed class SeenIssue
{
    public int Id { get; set; }
    public int Comments { get; set; }
    public bool Resolved { get; set; }
}

/// <summary>
/// The season watch's state for one person on one Jellyfin server: what it is telling them, what
/// they dismissed, and the series they asked never to hear about again. Keyed by server <i>and</i>
/// user: <see cref="ServerAccountData"/> holds one user per server, and someone else signing in on
/// this machine must not inherit these.
///
/// <para>The list of seasons each series had at the last look — what the next look compares with —
/// is not here but in a cache file beside the settings (<see cref="SeasonBaselineStore"/>): it is
/// hundreds of ids, and this file is the user's.</para>
/// </summary>
public sealed class SeasonWatchAccount
{
    public string ServerId { get; set; } = "";
    public string UserId { get; set; } = "";

    /// <summary>New seasons on Home's row now, newest first.</summary>
    public List<SeasonNotice> Notices { get; set; } = [];

    /// <summary>Seasons dismissed from the row, as <c>{seriesId}:{season}</c> — never said again.
    /// The newest few hundred are kept: a season is only ever new once.</summary>
    public List<string> Dismissed { get; set; } = [];

    /// <summary>Series never to be told about again, whatever arrives. Kept without a limit: each
    /// one is a choice someone made, and Settings lists them with a way back.</summary>
    public List<MutedSeries> Muted { get; set; } = [];

    public void Normalize()
    {
        Notices ??= [];
        Notices.RemoveAll(n => n is null || string.IsNullOrWhiteSpace(n.SeriesId) || n.Seasons is not { Count: > 0 });
        Dismissed = (Dismissed ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.Ordinal).ToList();
        Muted ??= [];
        Muted.RemoveAll(m => m is null || string.IsNullOrWhiteSpace(m.SeriesId));
    }
}

/// <summary>
/// "Season 3 of Overtime is new": a series whose every other season had been watched when one
/// (or several) more arrived, none of it watched yet.
/// </summary>
public sealed class SeasonNotice
{
    public string SeriesId { get; set; } = "";
    public string SeriesName { get; set; } = "";
    /// <summary>The new seasons, in order — more than one when they arrived together.</summary>
    public List<int> Seasons { get; set; } = [];
    /// <summary>The first new season's own id, whose first episode the card plays.</summary>
    public string FirstSeasonId { get; set; } = "";
    /// <summary>Episodes with a file across the new seasons.</summary>
    public int Episodes { get; set; }
    /// <summary>When the newest of them came into the library, by the server's date added — or
    /// when the watch saw it, when the server gave no date.</summary>
    public DateTimeOffset Added { get; set; }
    /// <summary>The series' provider ids, so muting it from the card outlives a re-added library.</summary>
    public int? TmdbId { get; set; }
    public int? TvdbId { get; set; }
}

/// <summary>A series muted for new seasons: its Jellyfin id, and the provider ids that survive a
/// library being removed and added again (which gives every series a new Jellyfin id).</summary>
public sealed class MutedSeries
{
    public string SeriesId { get; set; } = "";
    public string Name { get; set; } = "";
    public int? TmdbId { get; set; }
    public int? TvdbId { get; set; }

    /// <summary>Whether this is the series: the same Jellyfin id, or the same TMDB or TVDB id.</summary>
    public bool Matches(string seriesId, int? tmdbId, int? tvdbId) =>
        string.Equals(SeriesId, seriesId, StringComparison.Ordinal)
        || (TmdbId is { } tmdb && tmdb == tmdbId)
        || (TvdbId is { } tvdb && tvdb == tvdbId);
}

/// <summary>What the player does with an intro, or with the credits (<see cref="MediaSegment"/>).</summary>
public enum SkipMode
{
    /// <summary>Offers a button that skips it.</summary>
    Ask,
    /// <summary>Skips it, and says so with a way back.</summary>
    Auto,
    /// <summary>Plays it, and says nothing.</summary>
    Off,
}

/// <summary>How a library draws what it holds.</summary>
public enum LibraryLayout { Grid, List }

public sealed class ApertureSettingsData
{
    /// <summary>This installation's device id, generated on first run and never changed:
    /// the server keys sessions and "now playing" off it.</summary>
    public string DeviceId { get; set; } = "";

    public List<ServerAccountData> Servers { get; set; } = [];

    /// <summary>Request servers, one per Jellyfin server at most.</summary>
    public List<RequestServerAccountData> RequestServers { get; set; } = [];

    /// <summary>The server id to open on launch. Null means the connect screen.</summary>
    public string? ActiveServerId { get; set; }

    /// <summary>Volume 0–1, as the player last left it. A volume that resets to full on
    /// every launch is the kind of thing that makes people stop using an app at night.</summary>
    public float Volume { get; set; } = 1f;

    public bool Muted { get; set; }

    /// <summary>
    /// The audio language last chosen by hand, as the file labelled it ("eng", "Japanese").
    /// Applied to the next file that has a track matching it, which is what stops an
    /// evening of episodes from resetting to the file's default every time.
    /// </summary>
    public string? PreferredAudioLanguage { get; set; }

    /// <summary>The subtitle language last chosen, on the same terms.</summary>
    public string? PreferredSubtitleLanguage { get; set; }

    /// <summary>How a library draws its items: a shelf of posters, or a list of rows.
    /// A preference about reading, not about one library, so it is remembered once.</summary>
    public LibraryLayout Layout { get; set; } = LibraryLayout.Grid;

    /// <summary>Whether the poster grid captions its cards. Off is for people who know
    /// their own shelves by their covers; the accessible name still carries the title, so
    /// nothing is lost to a screen reader.</summary>
    public bool ShowCardTitles { get; set; } = true;

    /// <summary>
    /// The home rows in the order they are drawn, by key: <c>resume</c>, <c>nextup</c>,
    /// <c>upnext</c> for the combined row, and <c>latest:{libraryId}</c> for a library.
    /// Empty means the built-in order. A key that no longer exists is ignored rather than
    /// pruned — a library that is unshared for a week should come back where it was.
    /// </summary>
    public List<string> HomeRowOrder { get; set; } = [];

    /// <summary>Home rows that have been hidden, by the same keys. Hiding is not
    /// forgetting: home lists what it is not showing, and one click brings it back.</summary>
    public List<string> HiddenHomeRows { get; set; } = [];

    /// <summary>
    /// Whether "Continue watching" and "Next up" are drawn as one row. They answer the
    /// same question — what do I put on now — and on a server with an active household
    /// they are two half-empty shelves saying nearly the same thing.
    /// </summary>
    public bool CombineUpNext { get; set; }

    /// <summary>
    /// A ceiling for the stream in kilobits per second, or null for the file as it is.
    /// Null is right on a home network — the server sends the original and spends no CPU
    /// — and wrong over a link that cannot carry a 40 Mbit remux, which is the whole
    /// reason to set one.
    /// </summary>
    public int? MaxStreamingKbps { get; set; }

    /// <summary>What is done with what comes before the story: intros, recaps and advertisements.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<SkipMode>))]
    public SkipMode SkipIntros { get; set; }

    /// <summary>What is done with what comes after it: credits, and previews of the next episode.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<SkipMode>))]
    public SkipMode SkipCredits { get; set; }

    /// <summary>Whether subtitles were on when they were last touched. Separate from the
    /// language because "off" is a choice a client must not quietly forget — a file whose
    /// only subtitle track happens to match a remembered language should not turn them
    /// back on for someone who switched them off.</summary>
    public bool SubtitlesOn { get; set; }

    /// <summary>How much later than the picture the sound plays, in seconds (negative: earlier), for
    /// the television, soundbar or receiver it goes through: the room's, so one value for every film
    /// (docs/design/SYNC-OFFSETS.md §4).</summary>
    public double AudioDelaySeconds { get; set; }

    /// <summary>Whether downloads may use a metered network: mobile data, or a phone's hotspot. Off,
    /// they wait for Wi-Fi, as a film is a lot of someone's data plan (docs/design/OFFLINE-DOWNLOADS.md §4).</summary>
    public bool DownloadOnMobileData { get; set; }

    /// <summary>What a download is unless its sheet says otherwise: the original, or a smaller copy's
    /// size (docs/design/OFFLINE-DOWNLOADS.md §7). Settings → Downloads sets it, and so does each
    /// download's sheet, which remembers the last choice. By name, so a reordered list keeps it.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Downloads.DownloadQuality>))]
    public Downloads.DownloadQuality DownloadQuality { get; set; }

    /// <summary>Where new downloads go (docs/design/OFFLINE-DOWNLOADS.md §3): a memory card's folder on
    /// Android, a folder the user picked on the desktop; null for the device's own. Downloads already
    /// made stay where they are.</summary>
    public string? DownloadFolder { get; set; }

    /// <summary>Where the window was when Aperture last closed — the windowed bounds, if it
    /// was full screen — so it opens there again. Null until it has closed once.</summary>
    public HultUI.Core.Platform.WindowPlacement? WindowPlacement { get; set; }

    /// <summary>The new-season watch, per Jellyfin server and user (<see cref="SeasonWatchAccount"/>).</summary>
    public List<SeasonWatchAccount> SeasonWatch { get; set; } = [];

    public void Normalize()
    {
        SeasonWatch ??= [];
        SeasonWatch.RemoveAll(w => w is null || string.IsNullOrWhiteSpace(w.ServerId) || string.IsNullOrWhiteSpace(w.UserId));
        foreach (var watch in SeasonWatch) watch.Normalize();
        Servers ??= [];
        Servers.RemoveAll(s => string.IsNullOrWhiteSpace(s.Address) || string.IsNullOrWhiteSpace(s.ServerId));
        RequestServers ??= [];
        RequestServers.RemoveAll(r => string.IsNullOrWhiteSpace(r.Address) || string.IsNullOrWhiteSpace(r.JellyfinServerId));
        // One per Jellyfin server: the last one written wins, which is the one in use.
        RequestServers = RequestServers.GroupBy(r => r.JellyfinServerId, StringComparer.Ordinal)
            .Select(g => g.Last()).ToList();
        HomeRowOrder ??= [];
        HiddenHomeRows ??= [];
        // A key listed twice would make "move up" swap a row with itself.
        HomeRowOrder = HomeRowOrder.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();
        HiddenHomeRows = HiddenHomeRows.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();
        if (string.IsNullOrWhiteSpace(DeviceId)) DeviceId = Guid.NewGuid().ToString("N");
        Volume = Math.Clamp(Volume, 0f, 1f);
        if (ActiveServerId is not null && !Servers.Any(s => s.ServerId == ActiveServerId))
            ActiveServerId = null;
    }

    public ServerAccountData? Active =>
        ActiveServerId is null ? null : Servers.FirstOrDefault(s => s.ServerId == ActiveServerId);
}

/// <summary>
/// Where Aperture keeps what it knows between runs: a JSON file for identity and
/// preferences, the OS credential store for access tokens. The split is Junction's — a
/// settings file gets copied around, mailed, checked into dotfiles; an access token must
/// not travel with it.
/// </summary>
public sealed class ApertureSettings
{
    /// <summary>Credential-store service name; the account within it is the server id, so
    /// two servers never collide.</summary>
    public const string CredentialService = "aperture|jellyfin";

    private readonly ICredentialStore _credentials;
    private readonly JsonFile<ApertureSettingsData> _file;

    public ApertureSettings(ICredentialStore credentials, string? settingsPath = null)
    {
        _credentials = credentials;
        _file = new JsonFile<ApertureSettingsData>(settingsPath ?? DefaultPath, ApertureJsonContext.Default.ApertureSettingsData);
        Data = _file.Load() ?? new ApertureSettingsData();
        Data.Normalize();
    }

    public ApertureSettingsData Data { get; }

    /// <summary>The folder the settings file is in — where the caches that go with it are kept.</summary>
    public string Folder => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_file.Path)) ?? ConfigDirectory;

    /// <summary>The season watch's state for this server and user, made empty on first use (and not
    /// saved until something is put in it).</summary>
    public SeasonWatchAccount SeasonWatchFor(string serverId, string userId)
    {
        var found = Data.SeasonWatch.FirstOrDefault(w =>
            string.Equals(w.ServerId, serverId, StringComparison.Ordinal) && string.Equals(w.UserId, userId, StringComparison.Ordinal));
        if (found is not null) return found;
        found = new SeasonWatchAccount { ServerId = serverId, UserId = userId };
        Data.SeasonWatch.Add(found);
        return found;
    }

    /// <summary>This installation's identity, with the device id from the settings file.</summary>
    public DeviceIdentity Device => DeviceIdentity.New(Data.DeviceId);

    /// <summary>The access token for a server, or null when the store has none — which is
    /// also what a platform without a credential store returns, and means "ask the user to
    /// sign in again", not "something is broken".</summary>
    public string? TokenFor(string serverId) => _credentials.Read(CredentialService, serverId);

    /// <summary>Records a successful sign-in: identity to the file, token to the store.
    /// Returns false when the token could not be stored, in which case the session works
    /// but will not survive a restart — the UI says so rather than pretending.</summary>
    public bool Remember(ServerInfo server, SignedInUser user)
    {
        var existing = Data.Servers.FirstOrDefault(s => s.ServerId == server.Id);
        if (existing is null)
        {
            existing = new ServerAccountData { ServerId = server.Id, SignedInAt = DateTimeOffset.UtcNow };
            Data.Servers.Add(existing);
        }
        existing.Address = server.Address;
        existing.ServerName = server.Name;
        existing.Version = server.Version;
        existing.UserId = user.Id.ToString("N");
        existing.UserName = user.Name;
        existing.UserImageTag = user.PrimaryImageTag;
        existing.LastUsedAt = DateTimeOffset.UtcNow;
        Data.ActiveServerId = server.Id;

        bool stored = _credentials.Write(CredentialService, server.Id, user.AccessToken);
        Save();
        return stored;
    }

    /// <summary>Forgets a server: its token first (the part that matters), then its row —
    /// and the request server paired with it, whose session belongs to the same person.</summary>
    public void Forget(string serverId)
    {
        _credentials.Delete(CredentialService, serverId);
        Data.Servers.RemoveAll(s => s.ServerId == serverId);
        if (Data.ActiveServerId == serverId) Data.ActiveServerId = null;
        ForgetRequestServer(serverId, save: false);
        Save();
    }

    // ── The request server ───────────────────────────────────────────────

    /// <summary>Credential-store service for request-server secrets; the account is the
    /// Jellyfin server id the request server is paired with.</summary>
    public const string RequestCredentialService = "aperture|seerr";

    /// <summary>The request server paired with a Jellyfin server, or null.</summary>
    public RequestServerAccountData? RequestServerFor(string jellyfinServerId) =>
        Data.RequestServers.FirstOrDefault(r => r.JellyfinServerId == jellyfinServerId);

    /// <summary>The session cookie or API key for the request server paired with a Jellyfin
    /// server — which of the two is recorded in <see cref="RequestServerAccountData.Auth"/>.</summary>
    public string? RequestSecretFor(string jellyfinServerId) =>
        _credentials.Read(RequestCredentialService, jellyfinServerId);

    /// <summary>Records a request-server sign-in: who and where to the file, the secret to
    /// the store. False when the secret could not be stored — it works for this run only.</summary>
    public bool RememberRequestServer(RequestServerAccountData account, string secret)
    {
        Data.RequestServers.RemoveAll(r => r.JellyfinServerId == account.JellyfinServerId);
        Data.RequestServers.Add(account);
        bool stored = _credentials.Write(RequestCredentialService, account.JellyfinServerId, secret);
        Save();
        return stored;
    }

    /// <summary>Disconnects the request server paired with a Jellyfin server.</summary>
    public void ForgetRequestServer(string jellyfinServerId, bool save = true)
    {
        _credentials.Delete(RequestCredentialService, jellyfinServerId);
        Data.RequestServers.RemoveAll(r => r.JellyfinServerId == jellyfinServerId);
        if (save) Save();
    }

    /// <summary>Writes the file, keeping the previous one as <c>settings.json.bak</c>; best-effort
    /// (see <see cref="JsonFile{T}"/>).</summary>
    public void Save() => _file.Save(Data);

    /// <summary>Where the file lives: XDG on Linux, <c>%APPDATA%\Aperture</c> on Windows —
    /// the same lookup the other three apps use.</summary>
    public static string DefaultPath => Path.Combine(ConfigDirectory, "settings.json");

    public static string ConfigDirectory => AppFolders.Config("Aperture");
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ApertureSettingsData))]
[JsonSerializable(typeof(SeasonBaseline))]
[JsonSerializable(typeof(SubtitleOffsetList))]
internal partial class ApertureJsonContext : JsonSerializerContext;
