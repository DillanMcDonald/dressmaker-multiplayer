using System.Collections.Generic;
using System.IO;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;

namespace DressmakerVersus
{
    internal enum MatchPhase { None, Loading, Briefing, Designing, Voting, Results, Over }

    public class SubmitNotice
    {
        public int round;
        public string name;
        public int objectivesMet;
        public int objectivesTotal;
        public bool allMet;
        public bool hasDress = true;
        public bool hasPhoto = true;
        public int goldSpent;
        /// <summary>Each must-have's score against its target, in the brief's order, as the sketchbook showed it.</summary>
        public List<ObjectiveScore> objectives;
    }

    /// <summary>One finished round, kept for the end-of-match look back.</summary>
    internal sealed class RoundRecord
    {
        public int index;
        public string setter, theme, style, dressName;
        public List<string> mustHaves = new List<string>();
        public CSteamID winner;
        public int winnerPoints;
        public Texture2D photo;
        /// <summary>The photo as sent, so the host can pass it on to a player who rejoins.</summary>
        public byte[] jpeg;
    }

    /// <summary>A place in the standings. Equal points share a place ("1st, 1st, 3rd").</summary>
    internal struct Standing
    {
        public CSteamID id;
        public int points, place;
    }

    /// <summary>
    /// Match flow. Each round one player sets the brief, then everyone (the setter too) sews to it.
    /// When every dress is in, everyone ranks all the dresses, shown anonymously as A, B, C...;
    /// rankings become Borda points (first of N dresses = N-1 points). Everyone sets one brief.
    /// The lobby host decides (order, when phases change, the tally); everyone follows lobby chat
    /// messages, including the sender, which handles its own messages immediately.
    /// Nothing waits forever: the host moves on without anyone who leaves, never loads, or misses
    /// the hand-in or the vote, and can call time or skip a brief from the match menu.
    /// Someone who drops out without saying goodbye (a crash, a lost connection) keeps their seat for
    /// <see cref="ReconnectGraceSeconds"/>: their game comes back to the lobby by itself, and the host
    /// catches them up with a snapshot of the match sent straight to them.
    /// </summary>
    internal static class Match
    {
        /// <summary>How long the host waits for everyone to load the workshop before starting without them.</summary>
        private const float LoadGraceSeconds = 90f;
        /// <summary>After the sewing clock runs out: time to name, photograph and send a dress before the vote starts without it.</summary>
        private const float HandInGraceSeconds = 45f;
        /// <summary>A client whose own hand-in has stalled this long after time's up sends an empty one, so the host isn't left waiting.</summary>
        // After Round's own forced hand-in (name grace 20 s + ~13 s), before the host's 45 s cut-off.
        private const float GiveUpSeconds = 42f;
        /// <summary>A hand-in that's past the naming card should finish within a frame or two; this long means it broke.</summary>
        private const float StallSeconds = 15f;
        /// <summary>Voting time in timed matches; a few seconds more are allowed for ballots in flight.</summary>
        private const int VoteSeconds = 120;
        private const float VoteGraceSeconds = 5f;
        /// <summary>What everyone gets when the host calls time.</summary>
        public const int CallTimeSeconds = 60;
        /// <summary>How long a player who dropped out keeps their seat while their game tries to come back.</summary>
        public const float ReconnectGraceSeconds = 180f;
        /// <summary>How long to wait for the host's catch-up before asking again, and how many times to ask.</summary>
        private const float SyncRetrySeconds = 6f;
        private const int SyncTries = 5;
        /// <summary>How long a client may disagree with the host's published state before acting on it (lobby data lags chat a little).</summary>
        private const float StateGraceSeconds = 5f;

        public static MatchPhase Phase { get; private set; } = MatchPhase.None;
        public static bool Active => Phase != MatchPhase.None;
        public static List<CSteamID> SetterOrder { get; private set; } = new List<CSteamID>();
        public static int RoundIndex { get; private set; } = -1;
        /// <summary>Times around the table, fixed when the match starts.</summary>
        public static int Laps { get; private set; } = 1;
        public static int RoundCount => SetterOrder.Count * Laps;
        public static CSteamID Setter => RoundIndex >= 0 && RoundIndex < RoundCount ? SetterOrder[RoundIndex % SetterOrder.Count] : CSteamID.Nil;
        public static bool IAmSetter => Setter == SteamLobby.Me;

        public static Dictionary<CSteamID, SubmitNotice> Submissions { get; } = new Dictionary<CSteamID, SubmitNotice>();
        public static Dictionary<CSteamID, Texture2D> Photos { get; } = new Dictionary<CSteamID, Texture2D>();
        /// <summary>This round's dresses in the game's save format, to see them in 3D while voting.</summary>
        public static readonly Dictionary<CSteamID, string> DressJsons = new Dictionary<CSteamID, string>();
        /// <summary>Each dress's studio backdrop and light colour, so the 3D view shows it as its maker did.</summary>
        public static readonly Dictionary<CSteamID, (int environment, int light)> DressStudios = new Dictionary<CSteamID, (int, int)>();
        /// <summary>This round's photos as they were sent, kept to pass on to anyone who rejoins.</summary>
        private static Dictionary<CSteamID, byte[]> PhotoJpegs { get; } = new Dictionary<CSteamID, byte[]>();
        /// <summary>The dresses in ballot order; dress i is shown as letter A + i.</summary>
        public static List<CSteamID> VoteOrder { get; } = new List<CSteamID>();
        public static Dictionary<CSteamID, List<CSteamID>> Ballots { get; } = new Dictionary<CSteamID, List<CSteamID>>();
        public static Dictionary<CSteamID, int> RoundPoints { get; } = new Dictionary<CSteamID, int>();
        public static HashSet<CSteamID> RoundBonus { get; } = new HashSet<CSteamID>();
        public static Dictionary<CSteamID, int> Totals { get; } = new Dictionary<CSteamID, int>();
        public static List<RoundRecord> History { get; } = new List<RoundRecord>();
        /// <summary>The brief everyone is sewing to this round, with its theme and style resolved for display.</summary>
        public static BriefSpec CurrentBrief { get; private set; }
        public static string CurrentTheme { get; private set; } = "";
        public static string CurrentStyle { get; private set; }
        /// <summary>When this round's brief arrived: everyone's sewing clock counts from here.</summary>
        public static float BriefArrivedAt { get; private set; }
        /// <summary>When voting closes (realtime), or 0 if the vote has no time limit.</summary>
        public static float VoteEndsAt { get; private set; }

        /// <summary>Players still at the table, counting anyone who dropped out and may yet come back.</summary>
        public static IEnumerable<CSteamID> Present => SetterOrder.Where(id => _seated.Contains(id));

        /// <summary>Dropped out without saying goodbye; their seat is kept while their game tries to come back.</summary>
        public static bool IsAway(CSteamID id) => _away.ContainsKey(id);

        /// <summary>Who the match is waiting on right now (still loading, sewing or voting).</summary>
        public static List<CSteamID> WaitingOn
        {
            get
            {
                switch (Phase)
                {
                    case MatchPhase.Loading: return Present.Where(id => SteamLobby.Find(id)?.inGame != true).ToList();
                    case MatchPhase.Briefing: return Present.Where(id => id == Setter).ToList();
                    case MatchPhase.Designing: return Present.Where(id => !Submissions.ContainsKey(id)).ToList();
                    case MatchPhase.Voting: return Present.Where(id => !Ballots.ContainsKey(id)).ToList();
                    default: return new List<CSteamID>();
                }
            }
        }

        public static bool HaveHandedIn => Submissions.ContainsKey(SteamLobby.Me);

        public static int TotalOf(CSteamID id) => Totals.GetValueOrDefault(id);
        public static int RoundPointsOf(CSteamID id) => RoundPoints.GetValueOrDefault(id);

        /// <summary>This round's dresses, best first; ties keep ballot order but share a place.</summary>
        public static List<Standing> RoundStandings =>
            Rank(RoundPoints.OrderByDescending(kv => kv.Value).ThenBy(kv => VoteOrder.IndexOf(kv.Key)));

        /// <summary>Everyone's match total, best first.</summary>
        public static List<Standing> MatchStandings =>
            Rank(SetterOrder.Select(id => new KeyValuePair<CSteamID, int>(id, TotalOf(id))).OrderByDescending(kv => kv.Value));

        private static List<Standing> Rank(IEnumerable<KeyValuePair<CSteamID, int>> ordered)
        {
            var list = new List<Standing>();
            foreach (var kv in ordered)
            {
                int place = list.Count > 0 && list[list.Count - 1].points == kv.Value ? list[list.Count - 1].place : list.Count + 1;
                list.Add(new Standing { id = kv.Key, points = kv.Value, place = place });
            }
            return list;
        }

        /// <summary>The name its maker gave a dress, or its ballot letter.</summary>
        public static string DressName(CSteamID id) =>
            Submissions.TryGetValue(id, out var s) && !string.IsNullOrEmpty(s.name) ? $"\u201c{s.name}\u201d" : "Dress " + Letter(id);

        private static bool _startPending;
        private static string _setterName = "";
        private static float _phaseSince, _nextHostCheck;
        /// <summary>Set once a phase's window should be up; the in-game tick reopens it if a scene load took it away.</summary>
        private static bool _wantBrief, _wantVote;
        private static bool _gaveUp, _roundStarted;
        private static float _stuckSince;
        /// <summary>Whoever hosted before the current host: their last messages may still be on the way.</summary>
        private static CSteamID _formerHost = CSteamID.Nil;
        /// <summary>Who's still in the match: everyone who started it, less anyone who left or didn't come back.</summary>
        private static readonly HashSet<CSteamID> _seated = new HashSet<CSteamID>();
        /// <summary>Seated players missing from the lobby, with when they went.</summary>
        private static readonly Dictionary<CSteamID, float> _away = new Dictionary<CSteamID, float>();
        /// <summary>Players who said they're leaving: gone at once, not given time to come back.</summary>
        private static readonly HashSet<CSteamID> _byes = new HashSet<CSteamID>();
        /// <summary>We're back in the lobby and waiting for the host's catch-up; messages meanwhile are held.</summary>
        private static bool _awaitingSync;
        private static float _syncAskedAt;
        private static int _syncTries;
        private static readonly List<(CSteamID sender, string type, JObject p)> _held = new List<(CSteamID, string, JObject)>();
        private static readonly List<(CSteamID owner, int round, byte[] jpeg)> _heldPhotos = new List<(CSteamID, int, byte[])>();
        /// <summary>Steam dropped us from the lobby (a lost connection): no hosting decisions until we're back.</summary>
        private static bool _dropped;
        private static float _nextConnectionCheck, _nextRejoinTry;
        /// <summary>What we sent this round that the host must have (brief, dress, ballot), sent again if it went missing while we were away.</summary>
        private static JObject _myBrief, _mySubmit, _myBallot;
        /// <summary>When we last sent (or resent) whichever of those the host hasn't confirmed yet.</summary>
        private static float _mineSentAt;
        /// <summary>This catch-up is for a client that never left but fell out of step (a lost message), not a rejoin.</summary>
        private static bool _resyncing;
        private static float _nextStateCheck, _offSince;
        private static string _offKey;
        /// <summary>Dresses and ballots that arrived before this client reached their phase (lobby chat has no order across senders).</summary>
        private static readonly List<(CSteamID sender, string type, JObject p)> _early = new List<(CSteamID, string, JObject)>();

        public static void Hook()
        {
            SteamLobby.MessageReceived += OnMessage;
            SteamLobby.Changed += OnLobbyChanged;
            SteamLobby.OwnerChanged += OnOwnerChanged;
            SteamLobby.Rejoined += OnRejoined;
            SteamLobby.JoinFailed += OnJoinFailed;
            SteamLobby.SteamReconnected += CheckConnection;
            Direct.Received += OnDirect;
            Round.Submitted += OnLocalSubmitted;
            PhotoShare.Received += OnPhoto;
        }

        private static void SetPhase(MatchPhase phase)
        {
            Phase = phase;
            _phaseSince = Time.realtimeSinceStartup;
            _nextHostCheck = 0;
        }

        private static void ResetState()
        {
            RoundIndex = -1;
            SetterOrder.Clear();
            Laps = 1;
            TestSeed.Reset();
            Round.Savings = 0;
            Totals.Clear();
            foreach (var r in History) if (r.photo != null) Object.Destroy(r.photo);
            History.Clear();
            _early.Clear();
            _seated.Clear();
            _away.Clear();
            _byes.Clear();
            _held.Clear();
            _heldPhotos.Clear();
            _awaitingSync = _dropped = _resyncing = false;
            _offKey = null;
            _formerHost = CSteamID.Nil;
            _wantVote = false;
            ResetRound();
        }

        private static void ResetRound()
        {
            Submissions.Clear();
            foreach (var t in Photos.Values) if (t != null && !History.Any(r => r.photo == t)) Object.Destroy(t); // the winners' live on in the look back
            Photos.Clear();
            PhotoJpegs.Clear();
            DressJsons.Clear();
            DressStudios.Clear();
            _myBrief = _mySubmit = _myBallot = null;
            VoteOrder.Clear();
            Ballots.Clear();
            RoundPoints.Clear();
            RoundBonus.Clear();
            _startPending = false;
            _wantBrief = false;
            _gaveUp = _roundStarted = false;
            _stuckSince = 0;
            VoteEndsAt = 0;
            CurrentBrief = null;
            CurrentTheme = "";
            CurrentStyle = null;
        }

        /// <summary>Time left in a timed round, counted from the brief's arrival (the customer's walk-up included). None once your dress is in.</summary>
        public static bool TryGetClock(out float total, out float left)
        {
            total = left = 0;
            if (Phase != MatchPhase.Designing || !VersusProfile.InGame || CurrentBrief == null || CurrentBrief.timeLimitSeconds <= 0 || HaveHandedIn) return false;
            total = CurrentBrief.timeLimitSeconds;
            left = Mathf.Max(0f, total - (Time.realtimeSinceStartup - BriefArrivedAt));
            return true;
        }

        // ---------- host ----------

        public static string LaunchBlocker()
        {
            var members = SteamLobby.Members;
            if (members.Count < Plugin.MinPlayers) return $"Need {Plugin.MinPlayers} sewists to start ({members.Count} so far)";
            var notReady = members.Where(m => !m.ready).Select(m => m.name).ToList();
            return notReady.Count > 0 ? "Waiting on " + string.Join(", ", notReady) : null;
        }

        public static void HostLaunch() =>
            SteamLobby.Send("match_start", new JObject
            {
                ["setterOrder"] = Ids(SteamLobby.Members.Select(m => m.id).ToList().Shuffled()),
                ["laps"] = Mathf.Clamp(SteamLobby.Settings.laps, 1, Steps.LapsMax),
            });

        /// <summary>Called every frame: reconnecting, and the host's deadlines (they pass without any message arriving).</summary>
        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (_awaitingSync && now - _syncAskedAt > SyncRetrySeconds) AskForSync();
            if (now > _nextStateCheck)
            {
                _nextStateCheck = now + 0.5f;
                PublishState();
                CheckInStep(now);
            }
            if (!Active) return;
            if (now > _nextConnectionCheck)
            {
                _nextConnectionCheck = now + 3f;
                CheckConnection();
            }
            ExpireAway(now);
            if (!SteamLobby.IsHost || _dropped || _awaitingSync || now < _nextHostCheck) return;
            _nextHostCheck = now + 0.5f;
            HostAdvance();
        }

        // ---------- dropping out and coming back ----------

        /// <summary>Still in the lobby? If Steam dropped us (a lost connection), get back in as soon as Steam is reachable.</summary>
        private static void CheckConnection()
        {
            if (!Active || !SteamLobby.InLobby || _awaitingSync) return;
            if (SteamLobby.StillMember())
            {
                _dropped = false;
                return;
            }
            if (!_dropped)
            {
                _dropped = true;
                Plugin.Log.LogWarning("Dropped out of the lobby");
                Notify.Show("Lost the connection to the circle. Trying to get you back...", 5f);
            }
            float now = Time.realtimeSinceStartup;
            if (!SteamUser.BLoggedOn() || now < _nextRejoinTry) return;
            _nextRejoinTry = now + 10f;
            SteamLobby.Rejoin();
        }

        /// <summary>Anyone who's been gone too long loses their seat, and the match carries on without them.</summary>
        private static void ExpireAway(float now)
        {
            if (_away.Count == 0) return;
            foreach (var kv in _away.Where(kv => now - kv.Value > ReconnectGraceSeconds).ToList())
            {
                _away.Remove(kv.Key);
                _seated.Remove(kv.Key);
                Plugin.Log.LogInfo($"{SteamLobby.Name(kv.Key)} didn't come back in time");
                if (Phase != MatchPhase.Over)
                    Notify.Show($"{SteamLobby.Name(kv.Key)} didn't make it back, so we'll carry on without them.", 5f);
                _nextHostCheck = 0;
            }
        }

        /// <summary>We're back in the lobby of a match we're seated in: ask the host to catch us up.</summary>
        private static void OnRejoined()
        {
            _dropped = false;
            if (SteamLobby.IsHost)
            {
                // Nobody took over while we were gone, so nobody has newer news; just send again what may have been lost.
                if (Active) ResendMine();
                return;
            }
            _resyncing = false;
            StartSync();
        }

        private static void StartSync()
        {
            _awaitingSync = true;
            _syncTries = 0;
            _held.Clear();
            _heldPhotos.Clear();
            AskForSync();
        }

        private static void AskForSync()
        {
            if (++_syncTries > SyncTries)
            {
                _awaitingSync = false;
                Plugin.Log.LogWarning("The host never caught us up");
                Notify.Show("Couldn't catch up with the match, sorry.", 6f);
                if (!Active && !_resyncing) { Rejoin.Clear(); SteamLobby.Leave(); }
                _resyncing = false;
                return;
            }
            _syncAskedAt = Time.realtimeSinceStartup;
            SteamLobby.Send("rejoin");
        }

        private static void OnJoinFailed(CSteamID lobby, string why)
        {
            Rejoin.OnJoinFailed(lobby, why);
            if (!Active || lobby != SteamLobby.Lobby) return;
            // The lobby we dropped out of is gone (or won't have us): the match is over for us.
            Plugin.Log.LogWarning("Couldn't get back into the match: " + why);
            Notify.Show("Couldn't get back to the circle, so that's the match for you. Sorry!", 6f);
            Leave();
            SteamLobby.Leave();
            UnityEngine.SceneManagement.SceneManager.LoadScene(SceneNames.TitleScreen);
        }

        /// <summary>The host's catch-up for a player who rejoined: the whole match, sent straight to them, then the photos.</summary>
        private static void SendSync(CSteamID to)
        {
            float now = Time.realtimeSinceStartup;
            var subs = new JObject();
            foreach (var kv in Submissions) subs[Key(kv.Key)] = JObject.FromObject(kv.Value);
            var ballots = new JObject();
            foreach (var kv in Ballots) ballots[Key(kv.Key)] = Ids(kv.Value);
            var points = new JObject();
            foreach (var kv in RoundPoints) points[Key(kv.Key)] = kv.Value;
            var totals = new JObject();
            foreach (var kv in Totals) totals[Key(kv.Key)] = kv.Value;
            var history = new JArray(History.Select(r => new JObject
            {
                ["index"] = r.index, ["setter"] = r.setter, ["theme"] = r.theme, ["style"] = r.style, ["dressName"] = r.dressName,
                ["winner"] = Key(r.winner), ["winnerPoints"] = r.winnerPoints, ["mustHaves"] = new JArray(r.mustHaves),
            }));
            Direct.Send(to, "sync", new JObject
            {
                ["setterOrder"] = Ids(SetterOrder),
                ["laps"] = Laps,
                ["index"] = RoundIndex,
                ["phase"] = (int)Phase,
                ["seated"] = Ids(_seated),
                ["brief"] = CurrentBrief == null ? null : JObject.FromObject(CurrentBrief),
                ["elapsed"] = CurrentBrief == null ? 0f : now - BriefArrivedAt,
                ["subs"] = subs,
                ["voteOrder"] = Ids(VoteOrder),
                ["ballots"] = ballots,
                ["voteLeft"] = VoteEndsAt > 0 ? Mathf.Max(1f, VoteEndsAt - now) : 0f,
                ["points"] = points,
                ["bonus"] = Ids(RoundBonus),
                ["totals"] = totals,
                ["history"] = history,
            });
            foreach (var kv in PhotoJpegs) PhotoShare.SendTo(to, RoundIndex, kv.Key, kv.Value);
            foreach (var kv in DressJsons) SendDress(to, kv.Key, kv.Value);
            foreach (var r in History.Where(r => r.jpeg != null)) PhotoShare.SendTo(to, r.index, r.winner, r.jpeg);
        }

        private static void OnDirect(CSteamID sender, string type, JObject p)
        {
            if (type == "dress") { OnDress(sender, p); return; }
            if (type != "sync") return;
            if (!_awaitingSync || sender != SteamLobby.Owner) { Plugin.Log.LogInfo("Ignored a catch-up we didn't ask for"); return; }
            try { ApplySync(p); }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Couldn't apply the catch-up: " + e);
                _awaitingSync = false;
            }
        }

        /// <summary>Take on the host's picture of the match, then pick up where we are: sewing, voting or watching.</summary>
        private static void ApplySync(JObject p)
        {
            float now = Time.realtimeSinceStartup;
            bool wasActive = Active;
            int oldIndex = RoundIndex;
            bool sewing = Round.Current != null || _startPending, wasStarted = _roundStarted;
            var myBrief = _myBrief;
            var mySubmit = _mySubmit;
            var myBallot = _myBallot;
            var myJpeg = PhotoJpegs.GetValueOrDefault(SteamLobby.Me);
            var myDress = DressJsons.GetValueOrDefault(SteamLobby.Me);
            var myStudio = DressStudios.TryGetValue(SteamLobby.Me, out var studio) ? studio : (-1, -1);
            int savings = wasActive ? Round.Savings : Rejoin.SavedGold(SteamLobby.Lobby);
            if (!wasActive && Rejoin.WasIn(SteamLobby.Lobby)) Round.InventoryMatch = SteamLobby.Lobby.m_SteamID;
            var held = _held.ToList();
            var heldPhotos = _heldPhotos.ToList();
            bool resync = _resyncing;
            _resyncing = false;

            ResetState(); // also clears _awaitingSync and the held lists
            Round.Savings = savings;
            SetterOrder = p["setterOrder"].Select(Id).ToList();
            Laps = Mathf.Max(1, (int?)p["laps"] ?? 1);
            RoundIndex = (int)p["index"];
            foreach (var id in p["seated"].Select(Id)) _seated.Add(id);
            _seated.Add(SteamLobby.Me);
            foreach (var id in SetterOrder.Where(id => _seated.Contains(id) && SteamLobby.Find(id) == null)) _away[id] = now;
            if (p["brief"] is JObject brief)
            {
                CurrentBrief = brief.ToObject<BriefSpec>();
                CurrentTheme = BriefLoader.OccasionOf(CurrentBrief);
                CurrentStyle = BriefLoader.ClientOf(CurrentBrief.client)?.PrettyName;
                BriefArrivedAt = now - ((float?)p["elapsed"] ?? 0f);
            }
            foreach (var kv in (JObject)p["subs"]) Submissions[Id(kv.Key)] = kv.Value.ToObject<SubmitNotice>();
            VoteOrder.AddRange(p["voteOrder"].Select(Id));
            foreach (var kv in (JObject)p["ballots"]) Ballots[Id(kv.Key)] = kv.Value.Select(Id).ToList();
            float voteLeft = (float?)p["voteLeft"] ?? 0f;
            VoteEndsAt = voteLeft > 0 ? now + voteLeft : 0;
            foreach (var kv in (JObject)p["points"]) RoundPoints[Id(kv.Key)] = (int)kv.Value;
            foreach (var b in p["bonus"]) RoundBonus.Add(Id(b));
            foreach (var kv in (JObject)p["totals"]) Totals[Id(kv.Key)] = (int)kv.Value;
            foreach (var r in p["history"])
            {
                var rec = new RoundRecord
                {
                    index = (int)r["index"], setter = (string)r["setter"], theme = (string)r["theme"], style = (string)r["style"],
                    dressName = (string)r["dressName"], winner = Id(r["winner"]), winnerPoints = (int)r["winnerPoints"],
                };
                rec.mustHaves.AddRange(r["mustHaves"].Select(m => (string)m));
                History.Add(rec);
            }
            _setterName = SteamLobby.Name(Setter);
            var phase = (MatchPhase)(int)p["phase"];
            SetPhase(phase);
            Plugin.Log.LogInfo($"Caught up: round {RoundIndex + 1}/{RoundCount}, {phase}, {Submissions.Count} dresses in, {Ballots.Count} ballots");

            // Our own round: keep sewing if it's the same one, start it if we missed it, or put it away.
            bool sameRound = wasActive && oldIndex == RoundIndex;
            bool handedIn = Submissions.ContainsKey(SteamLobby.Me);
            bool resendDress = sameRound && phase == MatchPhase.Designing && !handedIn && mySubmit != null;
            if (phase == MatchPhase.Designing && !handedIn && !resendDress)
            {
                if (sameRound && sewing) { _roundStarted = wasStarted; _startPending = Round.Current == null; }
                else { AbortRound("caught up"); _startPending = true; }
            }
            else AbortRound("caught up");

            // Anything we sent while we were away, which the host never got.
            if (sameRound)
            {
                if (phase == MatchPhase.Briefing && IAmSetter && myBrief != null) SteamLobby.Send("brief", myBrief);
                if (resendDress)
                {
                    if (myJpeg != null)
                    {
                        var tex = PhotoShare.Decode(myJpeg);
                        if (tex != null) SetPhoto(SteamLobby.Me, tex);
                        PhotoJpegs[SteamLobby.Me] = myJpeg;
                        PhotoShare.SendToOthers(RoundIndex, myJpeg);
                    }
                    if (myDress != null) ShareDress(myDress, myStudio);
                    SteamLobby.Send("submitted", mySubmit);
                }
                if (phase == MatchPhase.Voting && !HaveVoted && myBallot != null) SteamLobby.Send("ballot", myBallot);
            }

            // Windows for where the match is now; the in-game tick opens them once the workshop is up.
            BriefWindow.Close();
            if (VoteWindow.IsOpen) VoteWindow.Close();
            _wantBrief = phase == MatchPhase.Briefing && IAmSetter;
            _wantVote = phase >= MatchPhase.Voting;
            LobbyWindow.Close();
            SteamLobby.SyncPresence();
            Rejoin.Save();
            if (!wasActive) SteamLobby.SetMemberFlag(SteamLobby.MemberReady, false); // ready again for the next match, from the lobby
            Notify.Show(resync ? "Caught up with the circle." : "You're back in the match!", 4f);
            if (!VersusProfile.Active) VersusProfile.Enter();

            foreach (var (sender, type, msg) in held) Handle(sender, type, msg);
            foreach (var (owner, round, jpeg) in heldPhotos) OnPhoto(owner, round, jpeg);
        }

        /// <summary>We kept the lobby while away: send again what we sent this round, in case it was lost.</summary>
        private static void ResendMine()
        {
            if (_myBrief != null && Phase == MatchPhase.Briefing) SteamLobby.Send("brief", _myBrief);
            if (_mySubmit != null && Phase == MatchPhase.Designing) SteamLobby.Send("submitted", _mySubmit);
            if (_myBallot != null && Phase == MatchPhase.Voting) SteamLobby.Send("ballot", _myBallot);
        }

        // ---------- keeping in step ----------
        // Lobby chat is reliable in practice, but one lost message could leave a player on the wrong screen for good.
        // So the host also publishes where the match is as lobby data, which Steam keeps in step for every member
        // (and hands to anyone joining). Each client checks it against its own picture: behind means ask for the
        // catch-up; its own brief, dress or ballot not listed means send it again. Every message involved is safe to
        // apply twice, so a resend or an unneeded catch-up costs nothing.

        private static void PublishState()
        {
            if (!SteamLobby.IsHost || _dropped || _awaitingSync) return;
            SteamLobby.SetState(!Active ? "" : new JObject
            {
                ["i"] = RoundIndex,
                ["p"] = (int)Phase,
                ["s"] = Ids(Submissions.Keys),
                ["b"] = Ids(Ballots.Keys),
                ["r"] = History.Count,
            }.ToString(Newtonsoft.Json.Formatting.None));
        }

        private static void CheckInStep(float now)
        {
            if (SteamLobby.IsHost || !SteamLobby.InLobby || _dropped || _awaitingSync) { _offKey = null; return; }
            JObject st;
            try { st = JObject.Parse(SteamLobby.State); }
            catch { _offKey = null; return; }
            int index = (int?)st["i"] ?? -1;
            var phase = (MatchPhase)((int?)st["p"] ?? 0);
            var subs = st["s"]?.Select(Id).ToList() ?? new List<CSteamID>();
            var ballots = st["b"]?.Select(Id).ToList() ?? new List<CSteamID>();
            int scored = (int?)st["r"] ?? 0;
            bool here = Active && index == RoundIndex && phase == Phase;

            // The host hasn't got what we sent: send it again (once every few seconds until it's listed).
            // A setter moves on to sewing as soon as it sends the brief, so the host still briefing means it's lost.
            if (Active && index == RoundIndex && now - _mineSentAt > StateGraceSeconds)
            {
                string again = null;
                if (phase == MatchPhase.Briefing && _myBrief != null) { again = "brief"; SteamLobby.Send("brief", _myBrief); }
                else if (!here) { }
                else if (Phase == MatchPhase.Designing && _mySubmit != null && !subs.Contains(SteamLobby.Me)) { again = "dress"; SteamLobby.Send("submitted", _mySubmit); }
                else if (Phase == MatchPhase.Voting && _myBallot != null && !ballots.Contains(SteamLobby.Me)) { again = "ballot"; SteamLobby.Send("ballot", _myBallot); }
                if (again != null)
                {
                    _mineSentAt = now;
                    Plugin.Log.LogWarning($"The host hasn't got our {again}; sending it again");
                }
            }

            // Are we where the host is? (Ahead is fine: the host's state lags its own messages a little.)
            string off = null;
            if (!Active)
            {
                if (phase == MatchPhase.Loading && SteamLobby.Seated(SteamLobby.Lobby).Contains(SteamLobby.Me)) off = "missed the start";
            }
            else if (Phase == MatchPhase.Over) { }
            else if (phase == MatchPhase.Over) off = "missed the end";
            else if (index > RoundIndex || (index == RoundIndex && phase > Phase)) off = "behind";
            else if (index == RoundIndex && History.Count < scored) off = "missed a round's scores"; // the next round came, but not the results before it
            else if (here && Phase == MatchPhase.Designing && subs.Any(id => !Submissions.ContainsKey(id))) off = "missing a dress";
            if (off == null) { _offKey = null; return; }

            string key = $"{off} {index} {phase} {subs.Count} {scored}";
            if (key != _offKey) { _offKey = key; _offSince = now; return; }
            if (now - _offSince < StateGraceSeconds) return;
            _offKey = null;

            Plugin.Log.LogWarning($"Out of step with the host ({off}: host at round {index + 1} {phase}, us at round {RoundIndex + 1} {Phase}); catching up");
            if (off == "missed the end") Handle(SteamLobby.Owner, "match_over", new JObject());
            else
            {
                _resyncing = true;
                StartSync();
            }
        }

        /// <summary>
        /// The host's one check for whether the match can move on. Runs after every message, every
        /// lobby change (someone loaded, submitted, voted or left) and twice a second for deadlines.
        /// </summary>
        private static void HostAdvance()
        {
            if (!SteamLobby.IsHost || _dropped || _awaitingSync) return;
            // The host handles its own messages as it sends them, which lands back here: finish this pass
            // first (no skipping the same round twice), then look again.
            if (_advancing) { _again = true; return; }
            _advancing = true;
            try
            {
                for (int pass = 0; pass < 8; pass++)
                {
                    _again = false;
                    AdvanceOnce();
                    if (!_again) break;
                }
            }
            finally { _advancing = false; }
        }

        private static bool _advancing, _again;

        private static void AdvanceOnce()
        {
            float now = Time.realtimeSinceStartup;

            // Everyone else has gone home: nobody left to sew against.
            if (Phase >= MatchPhase.Briefing && Phase <= MatchPhase.Results && SetterOrder.Count > 1 && Present.Count() < 2)
            {
                Plugin.Log.LogInfo("Everyone else left; ending the match");
                SteamLobby.Send("match_over", new JObject { ["alone"] = true });
                return;
            }

            switch (Phase)
            {
                case MatchPhase.Loading:
                    var arriving = WaitingOn;
                    if (arriving.Count > 0 && now - _phaseSince < LoadGraceSeconds) break;
                    if (arriving.Count > 0) Plugin.Log.LogInfo("Starting without " + Names(arriving) + " (still loading)");
                    StartRound(0);
                    break;

                case MatchPhase.Briefing:
                    // The setter left (or didn't come back in time) before sending a brief: skip their round rather than wait forever.
                    if (!_seated.Contains(Setter)) SkipRound();
                    break;

                case MatchPhase.Designing:
                    var sewing = WaitingOn;
                    bool late = CurrentBrief != null && CurrentBrief.timeLimitSeconds > 0 &&
                                now - BriefArrivedAt > CurrentBrief.timeLimitSeconds + HandInGraceSeconds;
                    if (sewing.Count > 0 && !late) break;
                    if (sewing.Count > 0) Plugin.Log.LogInfo("Hand-in closed without " + Names(sewing));
                    // Anyone who never handed in still gets a place on the rack, empty, so the vote can go on.
                    SteamLobby.Send("vote_start", new JObject
                    {
                        ["index"] = RoundIndex,
                        ["order"] = Ids(Submissions.Keys.Concat(sewing).Distinct().ToList().Shuffled()),
                        ["missing"] = Ids(sewing),
                        ["seconds"] = SteamLobby.Settings.timeLimitMinutes > 0 ? VoteSeconds : 0,
                    });
                    break;

                case MatchPhase.Voting:
                    bool closed = VoteEndsAt > 0 && now > VoteEndsAt + VoteGraceSeconds;
                    if (WaitingOn.Count == 0 || closed) SendTally();
                    break;
            }
        }

        /// <summary>Round <paramref name="index"/>, or the next one whose setter is still here; the end if there's none.</summary>
        private static void StartRound(int index)
        {
            while (index < RoundCount && !_seated.Contains(SetterOrder[index % SetterOrder.Count])) index++;
            if (index >= RoundCount) SteamLobby.Send("match_over");
            else SteamLobby.Send("round", new JObject { ["index"] = index });
        }

        private static void SkipRound()
        {
            Plugin.Log.LogInfo($"Skipping round {RoundIndex + 1} ({_setterName}'s brief)");
            SteamLobby.Send("round_skipped", new JObject { ["index"] = RoundIndex });
            StartRound(RoundIndex + 1);
        }

        public static bool CanAdvance => SteamLobby.IsHost && Phase == MatchPhase.Results;

        public static void HostNextRound()
        {
            if (CanAdvance) StartRound(RoundIndex + 1);
        }

        /// <summary>The host's way past someone who's stuck, offered in the match menu: (label, enabled, confirm title, confirm text, action).</summary>
        public static (string label, bool enabled, string title, string text, System.Action act)? HostAction()
        {
            if (!SteamLobby.IsHost) return null;
            switch (Phase)
            {
                case MatchPhase.Briefing when !IAmSetter:
                    return ("Skip this brief", true, $"Skip {_setterName}'s brief?",
                        $"Their round is skipped and the next brief comes up. Only do this if {_setterName} is stuck or away.", HostSkipBrief);
                case MatchPhase.Designing:
                    bool roomy = !TryGetHostClock(out float left) || left > CallTimeSeconds + 1;
                    return (roomy ? "Call time" : "Time's nearly up", roomy, "Call time?",
                        $"Everyone gets {Words.Plural(CallTimeSeconds / 60, "minute")} to finish and hand in, then it's time to vote.", HostCallTime);
                // Timed matches close the vote on the clock; untimed ones have no clock, so the host can end a stalled vote.
                case MatchPhase.Voting when VoteEndsAt <= 0:
                    return ("Count the votes", Ballots.Count > 0, "Count the votes now?",
                        "Anyone who hasn't voted yet won't get a say this round.", HostCountVotes);
                case MatchPhase.Results:
                    return (RoundIndex + 1 >= RoundCount ? "Final results" : "Next round", true, null, null, HostNextRound);
                default:
                    return null;
            }
        }

        private static bool TryGetHostClock(out float left)
        {
            left = 0;
            if (CurrentBrief == null || CurrentBrief.timeLimitSeconds <= 0) return false;
            left = CurrentBrief.timeLimitSeconds - (Time.realtimeSinceStartup - BriefArrivedAt);
            return true;
        }

        private static void HostSkipBrief()
        {
            if (SteamLobby.IsHost && Phase == MatchPhase.Briefing) SkipRound();
        }

        private static void HostCallTime()
        {
            if (SteamLobby.IsHost && Phase == MatchPhase.Designing)
                SteamLobby.Send("call_time", new JObject { ["index"] = RoundIndex, ["seconds"] = CallTimeSeconds });
        }

        public static void HostCountVotes()
        {
            if (SteamLobby.IsHost && Phase == MatchPhase.Voting && Ballots.Count > 0) SendTally();
        }

        /// <summary>Borda count: with N dresses, a first place is worth N-1 points and a last place 0.</summary>
        private static void SendTally()
        {
            int n = VoteOrder.Count;
            var points = VoteOrder.ToDictionary(id => id, id => 0);
            foreach (var ranking in Ballots.Values)
                for (int r = 0; r < ranking.Count; r++)
                    points[ranking[r]] += n - 1 - r;
            var bonus = SteamLobby.Settings.objectiveBonus
                ? VoteOrder.Where(id => Submissions.TryGetValue(id, out var s) && s.allMet).ToList()
                : new List<CSteamID>();
            foreach (var id in bonus) points[id] += 1;

            var pts = new JObject();
            foreach (var kv in points) pts[Key(kv.Key)] = kv.Value;
            SteamLobby.Send("results", new JObject { ["index"] = RoundIndex, ["points"] = pts, ["bonus"] = Ids(bonus) });
        }

        // ---------- setter ----------

        public static void SendBrief(BriefSpec spec)
        {
            if (!IAmSetter || Phase != MatchPhase.Briefing)
            {
                Plugin.Log.LogWarning($"Brief not sent: setter={IAmSetter}, phase={Phase}, round={RoundIndex + 1}/{RoundCount}");
                return;
            }
            _myBrief = new JObject { ["index"] = RoundIndex, ["spec"] = JObject.FromObject(spec) };
            _mineSentAt = Time.realtimeSinceStartup;
            SteamLobby.Send("brief", _myBrief);
        }

        // ---------- everyone ----------

        public static void SendBallot(List<CSteamID> ranking)
        {
            if (Phase != MatchPhase.Voting) return;
            _myBallot = new JObject { ["index"] = RoundIndex, ["ranking"] = Ids(ranking) };
            _mineSentAt = Time.realtimeSinceStartup;
            SteamLobby.Send("ballot", _myBallot);
        }

        public static bool HaveVoted => Ballots.ContainsKey(SteamLobby.Me);

        /// <summary>Called once when the versus workshop has loaded.</summary>
        public static void OnInGame()
        {
            if (Active) SteamLobby.SetMemberFlag(SteamLobby.MemberInGame, true);
        }

        /// <summary>
        /// Called every frame in the versus workshop: start a received brief once the game is ready, put back
        /// any window a scene load took away, and never leave the host waiting on a hand-in that stalled.
        /// </summary>
        public static void InGameTick()
        {
            DeskBell.Sync();
            if (!Active) return;

            if (Theme.Ready && _wantBrief && Phase == MatchPhase.Briefing && IAmSetter && !BriefWindow.IsOpen) BriefWindow.Open();
            if (Theme.Ready && _wantVote && Phase >= MatchPhase.Voting && !VoteWindow.IsOpen) VoteWindow.Open();
            if (Phase == MatchPhase.Designing && VoteWindow.IsOpen) VoteWindow.Close(); // last round's results, if the wipe was missed

            if (_startPending && Round.Current == null)
            {
                _startPending = false;
                _roundStarted = Round.Start(CurrentBrief, BriefArrivedAt);
                if (!_roundStarted)
                {
                    // Couldn't set up the round here: hand in an empty dress rather than hold everyone up.
                    Plugin.Log.LogWarning("Round didn't start on this client; handing in nothing");
                    SendEmptySubmission();
                }
            }
            WatchHandIn();
        }

        /// <summary>
        /// The host waits for every dress, so a hand-in that breaks on this client (an error mid-way, or the round
        /// gone without a dress being sent) must still send something: an empty dress, and on to the vote.
        /// </summary>
        private static void WatchHandIn()
        {
            if (Phase != MatchPhase.Designing || _gaveUp || _startPending || HaveHandedIn) { _stuckSince = 0; return; }
            float now = Time.realtimeSinceStartup;
            var round = Round.Current;
            bool stuck = round == null ? _roundStarted : round.submitting && !NameDressWindow.IsOpen;
            if (!stuck) _stuckSince = 0;
            else if (_stuckSince == 0) _stuckSince = now;
            bool stalled = stuck && now - _stuckSince > StallSeconds;
            bool late = CurrentBrief != null && CurrentBrief.timeLimitSeconds > 0 && now - BriefArrivedAt > CurrentBrief.timeLimitSeconds + GiveUpSeconds;
            if (!stalled && !late) return;

            _gaveUp = true;
            Plugin.Log.LogWarning($"Hand-in {(stalled ? "stalled" : "never finished")}; sending an empty dress");
            AbortRound("hand-in stalled");
            SendEmptySubmission();
            Notify.Show("Your dress got tangled on the way to the rack, sorry! It's up as \"nothing sewn\".", 6f);
        }

        private static void SendEmptySubmission() =>
            SendSubmission(new SubmitNotice { round = RoundIndex, name = "", hasDress = false, hasPhoto = false });

        private static void SendSubmission(SubmitNotice n)
        {
            _mySubmit = JObject.FromObject(n);
            _mineSentAt = Time.realtimeSinceStartup;
            SteamLobby.Send("submitted", _mySubmit);
            Rejoin.Save(); // the piggy bank changed
        }

        /// <summary>Stop a round that can't be handed in any more (the vote started without it, or it stalled).</summary>
        private static void AbortRound(string reason)
        {
            _startPending = false;
            if (Round.Current == null) return;
            try { Round.Abort(reason); }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Round abort failed: " + e);
                Round.Forget();
            }
        }

        public static void Leave()
        {
            // Leaving on purpose: say so, so nobody waits for us to come back.
            if (Active && Phase != MatchPhase.Over && SteamLobby.InLobby && !_dropped) SteamLobby.Send("bye");
            Rejoin.Clear();
            SetPhase(MatchPhase.None);
            ResetState();
            SteamLobby.SyncPresence();
            BriefWindow.Close();
            VoteWindow.Close();
            SteamLobby.SetMemberFlag(SteamLobby.MemberInGame, false);
        }

        private static string Key(CSteamID id) => id.m_SteamID.ToString();
        private static CSteamID Id(string s) => new CSteamID(ulong.Parse(s));
        private static CSteamID Id(JToken t) => Id((string)t);
        private static JArray Ids(IEnumerable<CSteamID> ids) => new JArray(ids.Select(Key));

        private static void OnMessage(CSteamID sender, string type, JObject p)
        {
            Handle(sender, type, p);
            if (SteamLobby.IsHost) HostAdvance();
        }

        /// <summary>
        /// Someone went or came back. Leaving on purpose (they said "bye") is final; vanishing keeps their seat
        /// for a while in case their game comes back.
        /// </summary>
        private static void OnLobbyChanged()
        {
            if (!Active && SteamLobby.InLobby && Rejoin.Attempting == SteamLobby.Lobby && !SteamLobby.Seated(SteamLobby.Lobby).Contains(SteamLobby.Me))
                Rejoin.Clear(); // that match is over: we're just back in their lobby
            if (Active && SteamLobby.InLobby && !_dropped && !_awaitingSync && SteamLobby.StillMember())
            {
                float now = Time.realtimeSinceStartup;
                foreach (var id in SetterOrder.Distinct().Where(id => id != SteamLobby.Me))
                {
                    bool here = SteamLobby.Find(id) != null;
                    if (here && (_away.Remove(id) | _seated.Add(id)))
                    {
                        _byes.Remove(id);
                        Plugin.Log.LogInfo($"{SteamLobby.Name(id)} is back");
                        if (Phase != MatchPhase.Over) Notify.Show($"{SteamLobby.Name(id)} is back!", 4f);
                    }
                    else if (!here && _seated.Contains(id) && !_away.ContainsKey(id))
                    {
                        if (_byes.Contains(id) || Phase == MatchPhase.Over) Depart(id);
                        else
                        {
                            _away[id] = now;
                            Plugin.Log.LogInfo($"{SteamLobby.Name(id)} dropped out; keeping their seat");
                            Notify.Show($"{SteamLobby.Name(id)} lost their connection. We'll wait up to {Words.Minutes((int)ReconnectGraceSeconds)} for them to come back.", 6f);
                        }
                    }
                }
            }
            if (SteamLobby.IsHost) HostAdvance();
        }

        /// <summary>
        /// Someone said goodbye. With others still at the table the match carries on without them; but if they were the
        /// last one, ending the match would throw away everyone's work over a misclick or a crash back to the title.
        /// So keep their seat the full reconnect time, as if they'd dropped out, and end only if they don't come back.
        /// </summary>
        private static void Depart(CSteamID id)
        {
            if (Phase != MatchPhase.Over && _seated.Contains(id) && !_away.ContainsKey(id) && Present.Count(p => p != id) < 2)
            {
                _away[id] = Time.realtimeSinceStartup;
                Plugin.Log.LogInfo($"{SteamLobby.Name(id)} left; keeping their seat in case they come back");
                Notify.Show($"{SteamLobby.Name(id)} left the circle. We'll wait up to {Words.Minutes((int)ReconnectGraceSeconds)} in case they come back.", 6f);
                return;
            }
            Drop(id);
        }

        /// <summary>Gone for good: off the table, and the match carries on without them.</summary>
        private static void Drop(CSteamID id)
        {
            _away.Remove(id);
            if (!_seated.Remove(id)) return;
            Plugin.Log.LogInfo($"{SteamLobby.Name(id)} left the match");
            if (Phase != MatchPhase.Over) Notify.Show($"{SteamLobby.Name(id)} left the circle. We'll carry on without them.", 5f);
        }

        private static void OnOwnerChanged(CSteamID oldOwner)
        {
            _formerHost = oldOwner;
            if (!Active) return;
            Notify.Show(SteamLobby.IsHost ? "The host left, so you're hosting now." : $"{SteamLobby.Name(SteamLobby.Owner)} is hosting now.", 5f);
            _nextHostCheck = 0;
        }

        private static void Handle(CSteamID sender, string type, JObject p)
        {
            if (_awaitingSync && sender != SteamLobby.Me)
            {
                if (_held.Count < 64) _held.Add((sender, type, p));
                return;
            }
            bool fromHost = sender == SteamLobby.Owner || (sender == _formerHost && _formerHost.IsValid());
            bool thisRound = p != null && p["index"] != null && (int)p["index"] == RoundIndex;
            switch (type)
            {
                case "match_start" when sender == SteamLobby.Owner:
                    ResetState();
                    SetterOrder = p["setterOrder"].Select(Id).ToList();
                    Laps = Mathf.Max(1, (int?)p["laps"] ?? 1);
                    SetPhase(MatchPhase.Loading);
                    foreach (var id in SetterOrder.Where(id => SteamLobby.Find(id) != null)) _seated.Add(id);
                    SteamLobby.SetSeated(_seated); // only these players can come back in mid-match
                    SteamLobby.SyncPresence(); // no new joiners mid-match
                    Rejoin.Save();
                    SteamLobby.SetMemberFlag(SteamLobby.MemberReady, false); // ready again for the next match, from the lobby
                    LobbyWindow.Close();
                    Plugin.Log.LogInfo("Match starting. Setter order: " + string.Join(", ", SetterOrder.Select(SteamLobby.Name)));
                    VersusProfile.Enter();
                    break;

                case "round" when fromHost && Active && Phase != MatchPhase.Over && (int)p["index"] > RoundIndex:
                    AbortRound("new round");
                    RoundIndex = (int)p["index"];
                    ResetRound();
                    Rejoin.Save();
                    _setterName = SteamLobby.Name(Setter);
                    SetPhase(MatchPhase.Briefing);
                    _wantVote = false;
                    Theme.Sound("pageTurnSound");
                    int shown = RoundIndex;
                    Fx.Wipe($"Round {RoundIndex + 1}", IAmSetter ? "Your turn to set the brief" : $"{_setterName} is setting the brief", () =>
                    {
                        if (RoundIndex != shown || Phase != MatchPhase.Briefing) return;
                        VoteWindow.Close(); // the wipe itself says whose brief it is
                        _wantBrief = true;
                        if (IAmSetter && VersusProfile.InGame) BriefWindow.Open();
                    });
                    break;

                case "round_skipped" when fromHost && thisRound && Phase == MatchPhase.Briefing:
                    BriefWindow.Close();
                    _wantBrief = false;
                    Notify.Show(SteamLobby.Find(Setter) == null
                        ? $"{_setterName} left the circle, so their round is skipped."
                        : IAmSetter ? "The host skipped your brief. Next round!" : $"{_setterName}'s brief was skipped.", 5f);
                    break;

                case "brief" when sender == Setter && Phase == MatchPhase.Briefing && thisRound:
                    SetPhase(MatchPhase.Designing);
                    BriefArrivedAt = Time.realtimeSinceStartup;
                    BriefWindow.Close();
                    _wantBrief = false;
                    // The setter picks this round's budget and time (starting from the lobby's); kept within the lobby's ranges.
                    var spec = p["spec"].ToObject<BriefSpec>();
                    spec.costCap = Mathf.Clamp(spec.costCap, Steps.CostMin, Steps.CostMax);
                    spec.timeLimitSeconds = Mathf.Clamp(spec.timeLimitSeconds, 0, Steps.MinutesMax * 60);
                    CurrentBrief = spec;
                    spec.occasion = Words.Clean(spec.occasion, Words.OccasionLength);
                    CurrentTheme = BriefLoader.OccasionOf(spec);
                    CurrentStyle = BriefLoader.ClientOf(spec.client)?.PrettyName;
                    _startPending = true;
                    // No note here: the round's own (gold and clock) comes a moment later.
                    ReplayEarly();
                    break;

                case "brief" when sender == SteamLobby.Me: // our own, sent again in case the host missed it
                    break;

                case "brief":
                    Plugin.Log.LogWarning($"Brief ignored: from setter={sender == Setter}, phase={Phase}, index={(int?)p?["index"]} vs round {RoundIndex}");
                    break;

                case "call_time" when fromHost && Phase == MatchPhase.Designing && thisRound && CurrentBrief != null:
                    int limit = Mathf.CeilToInt(Time.realtimeSinceStartup - BriefArrivedAt) + Mathf.Max(10, (int?)p["seconds"] ?? CallTimeSeconds);
                    if (CurrentBrief.timeLimitSeconds > 0 && CurrentBrief.timeLimitSeconds <= limit) break;
                    CurrentBrief.timeLimitSeconds = limit;
                    if (Round.Current != null)
                    {
                        Round.Current.timeLimitSeconds = limit;
                        Round.Current.warnedThird = true; // this notice says it instead
                    }
                    SewingClock.Pulse();
                    Theme.Sound("pauseOpenSound");
                    Notify.Show(HaveHandedIn
                        ? $"Time's been called: everyone else has {Words.Minutes(limit - Mathf.CeilToInt(Time.realtimeSinceStartup - BriefArrivedAt))} to finish."
                        : $"Time's been called! {Words.Minutes(limit - Mathf.CeilToInt(Time.realtimeSinceStartup - BriefArrivedAt))} to finish and hand in.", 5f);
                    break;

                case "submitted" when SetterOrder.Contains(sender):
                    var n = p.ToObject<SubmitNotice>();
                    if (n.round > RoundIndex || (n.round == RoundIndex && Phase == MatchPhase.Briefing)) { KeepEarly(sender, type, p); break; }
                    if (n.round != RoundIndex || Phase != MatchPhase.Designing) break;
                    n.name = Words.Clean(n.name);
                    bool first = !Submissions.ContainsKey(sender);
                    Submissions[sender] = n;
                    if (!first) break;
                    if (sender == SteamLobby.Me)
                    {
                        // One note for the hand-in: how it did. The status bar says who's still sewing.
                        bool untimed = SteamLobby.IsHost && CurrentBrief != null && CurrentBrief.timeLimitSeconds <= 0 && WaitingOn.Count > 0;
                        Notify.Show(!n.hasDress ? "Handed in (nothing sewn)."
                            : $"Dress handed in! {n.objectivesMet} of {n.objectivesTotal} must-haves met, {n.goldSpent} gold spent" +
                              (Round.Savings > 0 && RoundIndex + 1 < RoundCount ? $", {Round.Savings} saved for next round." : "."), 6f);
                        if (untimed) Notify.Show("No clock this round: call time from the menu when you're ready.", 6f);
                    }
                    else if (SteamLobby.Find(sender) != null)
                        Notify.Show($"{SteamLobby.Name(sender)} handed in their dress!", 3f);
                    break;

                case "vote_start" when fromHost && Phase == MatchPhase.Designing && thisRound:
                    var missing = p["missing"]?.Select(Id).ToList() ?? new List<CSteamID>();
                    // The host's word is final: a dress it never got is empty for everyone, even if it reached us.
                    foreach (var id in missing)
                        Submissions[id] = new SubmitNotice { round = RoundIndex, name = "", hasDress = false, hasPhoto = false };
                    VoteOrder.Clear();
                    VoteOrder.AddRange(p["order"].Select(Id));
                    foreach (var id in VoteOrder.Where(id => !Submissions.ContainsKey(id)).ToList())
                        Submissions[id] = new SubmitNotice { round = RoundIndex, name = "", hasDress = false, hasPhoto = false };
                    int seconds = (int?)p["seconds"] ?? 0;
                    VoteEndsAt = seconds > 0 ? Time.realtimeSinceStartup + seconds : 0;
                    SetPhase(MatchPhase.Voting);
                    if (missing.Contains(SteamLobby.Me) || Round.Current != null || _startPending)
                    {
                        AbortRound("the vote started");
                        Notify.Show("Your dress didn't reach the rack in time, sorry! It's up as \"nothing sewn\".", 6f);
                    }
                    var others = missing.Where(id => id != SteamLobby.Me).ToList();
                    if (others.Count > 0)
                        Notify.Show($"No dress from {Names(others)} in time, so {(others.Count == 1 ? "theirs is" : "theirs are")} up empty.", 6f);
                    _wantVote = true;
                    VoteWindow.Open();
                    ReplayEarly();
                    break;

                case "ballot" when SetterOrder.Contains(sender):
                    int bIndex = (int?)p["index"] ?? -1;
                    if (bIndex > RoundIndex || (bIndex == RoundIndex && Phase < MatchPhase.Voting)) { KeepEarly(sender, type, p); break; }
                    if (Phase != MatchPhase.Voting || !thisRound) break;
                    var ranking = p["ranking"].Select(Id).ToList();
                    if (ranking.Count != VoteOrder.Count || ranking.Except(VoteOrder).Any()) break; // malformed
                    Ballots[sender] = ranking;
                    break;

                case "results" when fromHost && Phase == MatchPhase.Voting && thisRound:
                    RoundPoints.Clear();
                    foreach (var kv in (JObject)p["points"])
                    {
                        var id = Id(kv.Key);
                        RoundPoints[id] = (int)kv.Value;
                        Totals[id] = TotalOf(id) + (int)kv.Value;
                    }
                    RoundBonus.Clear();
                    foreach (var b in p["bonus"]) RoundBonus.Add(Id(b));
                    SetPhase(MatchPhase.Results);
                    RecordRound();
                    _wantVote = true;
                    VoteWindow.Open(); // now shows the results
                    break;

                case "bye" when sender != SteamLobby.Me && SetterOrder.Contains(sender):
                    _byes.Add(sender);
                    if (SteamLobby.Find(sender) == null) Depart(sender);
                    break;

                case "rejoin" when SteamLobby.IsHost && Active && sender != SteamLobby.Me && SetterOrder.Contains(sender):
                    _byes.Remove(sender);
                    _away.Remove(sender);
                    _seated.Add(sender);
                    Plugin.Log.LogInfo($"Catching {SteamLobby.Name(sender)} up");
                    SendSync(sender);
                    break;

                case "match_over" when fromHost && Active && Phase != MatchPhase.Over:
                    SteamLobby.SetSeated(new CSteamID[0]); // the match is done: the lobby is open to anyone again
                    Rejoin.Clear();
                    AbortRound("match over");
                    BriefWindow.Close();
                    SetPhase(MatchPhase.Over);
                    _wantVote = false;
                    Theme.Sound("pageTurnSound");
                    if (p?["alone"] != null) Notify.Show("Everyone else has gone home, so that's the match!", 6f);
                    Fx.Wipe("That's the match!", "Let's see who sewed best", () =>
                    {
                        if (Phase != MatchPhase.Over) return;
                        _wantVote = true;
                        VoteWindow.Open();
                    });
                    break;
            }
        }

        private static void KeepEarly(CSteamID sender, string type, JObject p)
        {
            if (_early.Count >= 32) _early.RemoveAt(0);
            _early.Add((sender, type, p));
        }

        /// <summary>The phase moved on: anything that arrived too soon gets another go (and waits again if still early).</summary>
        private static void ReplayEarly()
        {
            if (_early.Count == 0) return;
            var early = _early.ToList();
            _early.Clear();
            foreach (var (sender, type, p) in early) Handle(sender, type, p);
        }

        /// <summary>The round's top dress, kept (photo too) for the look back at the end.</summary>
        private static void RecordRound()
        {
            var standings = RoundStandings;
            if (standings.Count == 0) return;
            var winner = standings[0];
            var rec = new RoundRecord
            {
                index = RoundIndex,
                setter = _setterName,
                theme = CurrentTheme,
                style = CurrentStyle,
                dressName = DressName(winner.id),
                winner = winner.id,
                winnerPoints = winner.points,
            };
            if (CurrentBrief?.requirements != null) rec.mustHaves.AddRange(CurrentBrief.requirements.Select(BriefLoader.Describe));
            if (Photos.TryGetValue(winner.id, out var photo)) rec.photo = photo; // still shown on this round's results
            rec.jpeg = PhotoJpegs.GetValueOrDefault(winner.id);
            History.Add(rec);
        }

        /// <summary>Set after "Back to the lobby": the title screen reopens the lobby instead of the main menu.</summary>
        public static bool ReturnToLobbyPending { get; set; }

        /// <summary>End the match but stay in the lobby, so the same group can play again.</summary>
        public static void ReturnToLobby()
        {
            SteamLobby.SetSeated(new CSteamID[0]);
            Leave();
            SteamLobby.SetMemberFlag(SteamLobby.MemberReady, false);
            ReturnToLobbyPending = true;
            PlayerOptions.Save();
            PlayerProgress.Save();
            UnityEngine.SceneManagement.SceneManager.LoadScene(SceneNames.TitleScreen);
        }

        private static void OnLocalSubmitted(SubmissionResult r, string dir)
        {
            if (Phase != MatchPhase.Designing) return;
            // Photo first (peer to peer), so it's likely there by the time voting opens.
            string photo = Path.Combine(dir, "photo.png");
            if (r.hasPhoto && File.Exists(photo))
            {
                try
                {
                    var jpeg = PhotoShare.Compress(File.ReadAllBytes(photo), out var tex);
                    SetPhoto(SteamLobby.Me, tex);
                    PhotoJpegs[SteamLobby.Me] = jpeg;
                    PhotoShare.SendToOthers(RoundIndex, jpeg);
                    Plugin.Log.LogInfo($"Sent dress photo ({jpeg.Length / 1024} KB)");
                }
                catch (System.Exception e) { Plugin.Log.LogError("Couldn't share the photo: " + e); }
            }
            if (r.dressJson != null) ShareDress(r.dressJson, (r.environment, r.lightColor));
            foreach (var o in r.objectives) o.text = null; // the label says it; lobby messages are small
            SendSubmission(new SubmitNotice
            {
                round = RoundIndex,
                name = r.dressName,
                objectivesMet = r.objectivesMet,
                objectivesTotal = r.objectivesTotal,
                allMet = r.allObjectivesMet,
                goldSpent = r.goldSpent,
                hasDress = r.hasDress,
                hasPhoto = r.hasPhoto && Photos.ContainsKey(SteamLobby.Me),
                objectives = r.objectives,
            });
        }

        /// <summary>Our dress, peer to peer to everyone else (lobby messages are too small for it).</summary>
        private static void ShareDress(string json, (int environment, int light) studio)
        {
            DressJsons[SteamLobby.Me] = json;
            DressStudios[SteamLobby.Me] = studio;
            foreach (var m in SteamLobby.Members.Where(m => m.id != SteamLobby.Me)) SendDress(m.id, SteamLobby.Me, json);
        }

        private static void SendDress(CSteamID to, CSteamID owner, string json)
        {
            var studio = DressStudios.TryGetValue(owner, out var s) ? s : (-1, -1);
            Direct.Send(to, "dress", new JObject
            {
                ["index"] = RoundIndex, ["owner"] = Key(owner), ["json"] = json,
                ["env"] = studio.Item1, ["light"] = studio.Item2,
            });
        }

        /// <summary>A dress to see in 3D: from its maker, or passed on by the host after we rejoined.</summary>
        private static void OnDress(CSteamID sender, JObject p)
        {
            if (!Active || _awaitingSync || p == null) return; // a catch-up brings them again
            var owner = Id(p["owner"]);
            if (sender != owner && sender != SteamLobby.Owner) return;
            if ((int?)p["index"] != RoundIndex || !SetterOrder.Contains(owner)) return;
            var json = (string)p["json"];
            if (string.IsNullOrEmpty(json)) return;
            DressJsons[owner] = json;
            DressStudios[owner] = ((int?)p["env"] ?? -1, (int?)p["light"] ?? -1);
        }

        /// <summary>A dress photo: this round's, or (passed on by the host after we rejoined) an earlier round's winner.</summary>
        private static void OnPhoto(CSteamID owner, int round, byte[] jpeg)
        {
            if (_awaitingSync) { if (_heldPhotos.Count < 64) _heldPhotos.Add((owner, round, jpeg)); return; }
            if (!Active || round > RoundIndex) return;
            var rec = round < RoundIndex ? History.FirstOrDefault(r => r.index == round && r.winner == owner && r.photo == null) : null;
            if (round < RoundIndex && rec == null) return;
            var tex = PhotoShare.Decode(jpeg);
            if (tex == null) return;
            if (rec != null) { rec.photo = tex; rec.jpeg = jpeg; return; }
            SetPhoto(owner, tex);
            PhotoJpegs[owner] = jpeg;
        }

        private static void SetPhoto(CSteamID id, Texture2D tex)
        {
            if (Photos.TryGetValue(id, out var old) && old != null) Object.Destroy(old);
            Photos[id] = tex;
        }

        public static string Letter(CSteamID id)
        {
            int i = VoteOrder.IndexOf(id);
            return i < 0 ? "?" : ((char)('A' + i)).ToString();
        }

        // ---------- what everyone is waiting for ----------

        /// <summary>"Lacey", "Lacey and Bo", "Lacey, Bo and Cam", "Lacey, Bo and 2 others".</summary>
        public static string Names(IList<CSteamID> ids)
        {
            var names = ids.Select(id => SteamLobby.Name(id) + (IsAway(id) ? " (reconnecting)" : "")).ToList();
            if (names.Count > 3) return $"{names[0]}, {names[1]} and {names.Count - 2} others";
            return names.Count <= 1 ? names.FirstOrDefault() ?? "" : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];
        }

        private static string WaitingForDresses(IList<CSteamID> left) =>
            $"Waiting for {(left.Count == 1 ? "1 more dress" : left.Count + " more dresses")} ({Names(left)})";

        /// <summary>What this player is waiting on, or null when it's their move.</summary>
        public static string WaitingLine()
        {
            var waiting = WaitingOn;
            switch (Phase)
            {
                case MatchPhase.Loading:
                    return waiting.Count == 0 ? "Everyone's here!" : $"Waiting for {Names(waiting)} to arrive...";
                case MatchPhase.Briefing:
                    return IAmSetter ? null : $"{_setterName} is setting the brief...";
                case MatchPhase.Designing:
                    if (!HaveHandedIn) return null;
                    return waiting.Count == 0 ? "Every dress is in!" : "Dress handed in! " + WaitingForDresses(waiting);
                case MatchPhase.Voting:
                    if (!HaveVoted) return null;
                    return waiting.Count == 0 ? "Counting the votes..." : $"Vote sent! Waiting on {Names(waiting)}";
                case MatchPhase.Results:
                    return SteamLobby.IsHost ? null : $"Waiting for {SteamLobby.Name(SteamLobby.Owner)} to carry on...";
                default:
                    return null;
            }
        }

        /// <summary>The status bar's text: the round, and (briefly, it's a small bar) who everyone is waiting on.</summary>
        public static string PhaseTitle()
        {
            if (Phase == MatchPhase.None) return null;
            if (Phase == MatchPhase.Over) return "That's the match!";
            var waiting = WaitingOn;
            if (Phase == MatchPhase.Loading) return waiting.Count == 0 ? "Everyone's here!" : $"Waiting for {Names(waiting)} to arrive...";
            string round = "Round " + (RoundIndex + 1) + "  \u00b7  ";
            switch (Phase)
            {
                case MatchPhase.Briefing:
                    return round + (IAmSetter ? "Your turn to set the brief" : $"{_setterName} is setting the brief");
                case MatchPhase.Designing:
                    if (!HaveHandedIn) return round + "Sewing";
                    return round + (waiting.Count == 0 ? "Every dress is in!" : $"Handed in! Waiting on {Names(waiting)}");
                case MatchPhase.Voting:
                    if (!HaveVoted) return round + "Time to vote";
                    return round + (waiting.Count == 0 ? "Counting the votes..." : $"Vote sent! Waiting on {Names(waiting)}");
                default:
                    return round + (SteamLobby.IsHost ? "Results" : $"Results  \u00b7  Waiting for {SteamLobby.Name(SteamLobby.Owner)}");
            }
        }

        /// <summary>The longer line the match menu shows.</summary>
        public static string StatusLine()
        {
            string round = $"Round {RoundIndex + 1}/{RoundCount}";
            int players = Present.Count();
            switch (Phase)
            {
                case MatchPhase.Briefing:
                    return $"{round}  |  " + (IAmSetter ? "You're setting the brief" : $"{_setterName} is setting the brief");
                case MatchPhase.Designing: return $"{round}  |  Dresses in: {Submissions.Count}/{players}";
                case MatchPhase.Voting: return $"{round}  |  Voting  |  Ballots in: {Ballots.Count}/{players}";
                case MatchPhase.Results: return $"{round}  |  Results" + (SteamLobby.IsHost ? "" : "  |  Waiting for the host");
                default: return PhaseTitle();
            }
        }
    }
}
