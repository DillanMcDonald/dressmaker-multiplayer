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

        /// <summary>Players still at the table.</summary>
        public static IEnumerable<CSteamID> Present => SetterOrder.Where(id => SteamLobby.Find(id) != null);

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
        private static readonly HashSet<CSteamID> _seated = new HashSet<CSteamID>();
        /// <summary>Dresses and ballots that arrived before this client reached their phase (lobby chat has no order across senders).</summary>
        private static readonly List<(CSteamID sender, string type, JObject p)> _early = new List<(CSteamID, string, JObject)>();

        public static void Hook()
        {
            SteamLobby.MessageReceived += OnMessage;
            SteamLobby.Changed += OnLobbyChanged;
            SteamLobby.OwnerChanged += OnOwnerChanged;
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
            _formerHost = CSteamID.Nil;
            _wantVote = false;
            ResetRound();
        }

        private static void ResetRound()
        {
            Submissions.Clear();
            foreach (var t in Photos.Values) if (t != null && !History.Any(r => r.photo == t)) Object.Destroy(t); // the winners' live on in the look back
            Photos.Clear();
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

        /// <summary>Called every frame: the host's deadlines (they pass without any message arriving).</summary>
        public static void Tick()
        {
            if (!Active || !SteamLobby.IsHost || Time.realtimeSinceStartup < _nextHostCheck) return;
            _nextHostCheck = Time.realtimeSinceStartup + 0.5f;
            HostAdvance();
        }

        /// <summary>
        /// The host's one check for whether the match can move on. Runs after every message, every
        /// lobby change (someone loaded, submitted, voted or left) and twice a second for deadlines.
        /// </summary>
        private static void HostAdvance()
        {
            if (!SteamLobby.IsHost) return;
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
                    // The setter left before sending a brief: skip their round rather than wait forever.
                    if (SteamLobby.Find(Setter) == null) SkipRound();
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
            while (index < RoundCount && SteamLobby.Find(SetterOrder[index % SetterOrder.Count]) == null) index++;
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
                case MatchPhase.Voting:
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
            SteamLobby.Send("brief", new JObject { ["index"] = RoundIndex, ["spec"] = JObject.FromObject(spec) });
        }

        // ---------- everyone ----------

        public static void SendBallot(List<CSteamID> ranking)
        {
            if (Phase != MatchPhase.Voting) return;
            SteamLobby.Send("ballot", new JObject { ["index"] = RoundIndex, ["ranking"] = Ids(ranking) });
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
            SteamLobby.Send("submitted", new SubmitNotice { round = RoundIndex, name = "", hasDress = false, hasPhoto = false });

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

        /// <summary>Someone left: say so, and let the host move on without them.</summary>
        private static void OnLobbyChanged()
        {
            if (Active && SteamLobby.InLobby)
            {
                foreach (var id in _seated.Where(id => SteamLobby.Find(id) == null).ToList())
                {
                    _seated.Remove(id);
                    Plugin.Log.LogInfo($"{SteamLobby.Name(id)} left the match");
                    if (Phase != MatchPhase.Over) Notify.Show($"{SteamLobby.Name(id)} left the circle. We'll carry on without them.", 5f);
                }
            }
            if (SteamLobby.IsHost) HostAdvance();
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
            bool fromHost = sender == SteamLobby.Owner || (sender == _formerHost && _formerHost.IsValid());
            bool thisRound = p != null && p["index"] != null && (int)p["index"] == RoundIndex;
            switch (type)
            {
                case "match_start" when sender == SteamLobby.Owner:
                    ResetState();
                    SetterOrder = p["setterOrder"].Select(Id).ToList();
                    Laps = Mathf.Max(1, (int?)p["laps"] ?? 1);
                    SetPhase(MatchPhase.Loading);
                    foreach (var id in Present) _seated.Add(id);
                    SteamLobby.SyncPresence(); // no joining mid-match
                    SteamLobby.SetMemberFlag(SteamLobby.MemberReady, false); // ready again for the next match, from the lobby
                    LobbyWindow.Close();
                    Plugin.Log.LogInfo("Match starting. Setter order: " + string.Join(", ", SetterOrder.Select(SteamLobby.Name)));
                    VersusProfile.Enter();
                    break;

                case "round" when fromHost && Active && Phase != MatchPhase.Over && (int)p["index"] > RoundIndex:
                    AbortRound("new round");
                    RoundIndex = (int)p["index"];
                    ResetRound();
                    _setterName = SteamLobby.Name(Setter);
                    SetPhase(MatchPhase.Briefing);
                    _wantVote = false;
                    Theme.Sound("pageTurnSound");
                    int shown = RoundIndex;
                    Fx.Wipe($"Round {RoundIndex + 1}", IAmSetter ? "Your turn to set the brief" : $"{_setterName} is setting the brief", () =>
                    {
                        if (RoundIndex != shown || Phase != MatchPhase.Briefing) return;
                        VoteWindow.Close();
                        Notify.Show(IAmSetter
                            ? $"Round {RoundIndex + 1}: your turn to set the brief!"
                            : $"Round {RoundIndex + 1}: {_setterName} is setting the brief. Thread your needles...", 5f);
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
                    // Budget and time always come from the lobby, whatever the setter's client sent.
                    var spec = p["spec"].ToObject<BriefSpec>();
                    spec.costCap = SteamLobby.Settings.costCap;
                    spec.timeLimitSeconds = SteamLobby.Settings.timeLimitMinutes * 60;
                    CurrentBrief = spec;
                    CurrentTheme = BriefLoader.ThemeOf(spec)?.PrettyName ?? "";
                    var style = BriefLoader.StyleOf(spec.characterStyle);
                    CurrentStyle = style != null && style.questGiverCharacter != null ? BriefLoader.StyleName(style) : null;
                    _startPending = true;
                    Notify.Show(IAmSetter ? "Brief sent! Now sew your own." : "The brief is in your sketchbook. Get sewing!", 4f);
                    ReplayEarly();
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
                        var left = WaitingOn;
                        bool untimed = SteamLobby.IsHost && CurrentBrief != null && CurrentBrief.timeLimitSeconds <= 0;
                        Notify.Show(left.Count == 0 ? "Dress handed in! That's every dress."
                            : $"Dress handed in! {WaitingForDresses(left)}." + (untimed ? " You can call time from the menu." : ""), 6f);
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
                    Notify.Show(missing.Count == 0 ? "Every dress is in. Time to vote!" : "Time to vote!", 4f);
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

                case "match_over" when fromHost && Active && Phase != MatchPhase.Over:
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
            History.Add(rec);
        }

        /// <summary>Set after "Back to the lobby": the title screen reopens the lobby instead of the main menu.</summary>
        public static bool ReturnToLobbyPending { get; set; }

        /// <summary>End the match but stay in the lobby, so the same group can play again.</summary>
        public static void ReturnToLobby()
        {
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
                    PhotoShare.SendToOthers(RoundIndex, jpeg);
                    Plugin.Log.LogInfo($"Sent dress photo ({jpeg.Length / 1024} KB)");
                }
                catch (System.Exception e) { Plugin.Log.LogError("Couldn't share the photo: " + e); }
            }
            SteamLobby.Send("submitted", new SubmitNotice
            {
                round = RoundIndex,
                name = r.dressName,
                objectivesMet = r.objectivesMet,
                objectivesTotal = r.objectivesTotal,
                allMet = r.allObjectivesMet,
                goldSpent = r.goldSpent,
                hasDress = r.hasDress,
                hasPhoto = r.hasPhoto && Photos.ContainsKey(SteamLobby.Me),
            });
        }

        private static void OnPhoto(CSteamID sender, int round, byte[] jpeg)
        {
            if (round != RoundIndex || !Active) return;
            var tex = PhotoShare.Decode(jpeg);
            if (tex != null) SetPhoto(sender, tex);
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
            var names = ids.Select(SteamLobby.Name).ToList();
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
