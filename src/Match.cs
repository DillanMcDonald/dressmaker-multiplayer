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
        public string setter, theme, style;
        public List<string> mustHaves = new List<string>();
        public CSteamID winner;
        public string winnerName;
        public int winnerPoints;
        public Texture2D photo;
    }

    /// <summary>
    /// Match flow. Each round one player sets the brief, then everyone (the setter too) sews to it.
    /// When every dress is in, everyone ranks all the dresses, shown anonymously as A, B, C...;
    /// rankings become Borda points (first of N dresses = N-1 points). Everyone sets one brief.
    /// The lobby host decides (order, when phases change, the tally); everyone follows lobby chat
    /// messages, including the sender, which handles its own messages immediately.
    /// </summary>
    internal static class Match
    {
        public static MatchPhase Phase { get; private set; } = MatchPhase.None;
        public static bool Active => Phase != MatchPhase.None;
        public static List<CSteamID> SetterOrder { get; private set; } = new List<CSteamID>();
        public static int RoundIndex { get; private set; } = -1;
        public static int RoundCount => SetterOrder.Count;
        public static CSteamID Setter => RoundIndex >= 0 && RoundIndex < SetterOrder.Count ? SetterOrder[RoundIndex] : CSteamID.Nil;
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
        /// <summary>The brief everyone is sewing to this round.</summary>
        public static BriefSpec CurrentBrief { get; private set; }

        /// <summary>Players still at the table.</summary>
        public static IEnumerable<CSteamID> Present => SetterOrder.Where(id => SteamLobby.Find(id) != null);

        private static BriefSpec _pendingBrief;
        private static CSteamID _lastOwner = CSteamID.Nil;
        private static string _setterName = "";

        public static void Hook()
        {
            SteamLobby.MessageReceived += OnMessage;
            SteamLobby.Changed += OnMembersChanged;
            Round.Submitted += OnLocalSubmitted;
            PhotoShare.Received += OnPhoto;
        }

        private static void ResetState()
        {
            RoundIndex = -1;
            SetterOrder.Clear();
            Totals.Clear();
            foreach (var r in History) if (r.photo != null) Object.Destroy(r.photo);
            History.Clear();
            ResetRound();
        }

        private static void ResetRound()
        {
            Submissions.Clear();
            foreach (var t in Photos.Values) if (t != null) Object.Destroy(t);
            Photos.Clear();
            VoteOrder.Clear();
            Ballots.Clear();
            RoundPoints.Clear();
            RoundBonus.Clear();
            _pendingBrief = null;
            CurrentBrief = null;
            _clockSeconds = 0;
        }

        // Round clock, shared by everyone. Starts when the brief arrives.
        private static float _clockStart;
        private static int _clockSeconds;

        /// <summary>Time left in a timed round. While sewing, follow our own round, which auto-submits at zero.</summary>
        public static bool TryGetClock(out float total, out float left)
        {
            total = left = 0;
            if (Phase != MatchPhase.Designing || !VersusProfile.InGame) return false;
            var r = Round.Current;
            if (r != null && r.timeLimitSeconds > 0) { total = r.timeLimitSeconds; left = r.Remaining; return true; }
            if (_clockSeconds <= 0) return false;
            total = _clockSeconds;
            left = Mathf.Max(0f, _clockSeconds - (Time.realtimeSinceStartup - _clockStart));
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

        public static void HostLaunch()
        {
            var order = SteamLobby.Members.Select(m => m.id.m_SteamID.ToString()).ToList().Shuffled();
            SteamLobby.Send("match_start", new JObject { ["setterOrder"] = new JArray(order) });
        }

        /// <summary>Someone loaded, left or changed state: the host checks whether the match can move on.</summary>
        private static void OnMembersChanged()
        {
            // Host left and Steam handed the lobby to us: rebuild the results so the "Next round" button shows.
            if (SteamLobby.Owner != _lastOwner)
            {
                bool promoted = _lastOwner.IsValid() && SteamLobby.IsHost && Active;
                _lastOwner = SteamLobby.Owner;
                if (promoted)
                {
                    Notify.Show("The host left, so you're hosting now.", 5f);
                    if (Phase == MatchPhase.Results && VoteWindow.IsOpen) VoteWindow.Open();
                }
            }
            if (!SteamLobby.IsHost) return;
            switch (Phase)
            {
                case MatchPhase.Loading:
                    if (SetterOrder.All(id => SteamLobby.Find(id)?.inGame == true))
                        SteamLobby.Send("round", new JObject { ["index"] = 0 });
                    break;
                case MatchPhase.Briefing:
                    // The setter left before sending a brief: skip their round rather than wait forever.
                    if (SteamLobby.Find(Setter) == null)
                    {
                        Plugin.Log.LogInfo($"Setter {_setterName} left during the brief; skipping round {RoundIndex + 1}");
                        SteamLobby.Send("round_skipped", new JObject { ["index"] = RoundIndex });
                        if (RoundIndex + 1 >= RoundCount) SteamLobby.Send("match_over");
                        else SteamLobby.Send("round", new JObject { ["index"] = RoundIndex + 1 });
                    }
                    break;
                case MatchPhase.Designing: HostTryStartVote(); break;
                case MatchPhase.Voting: HostTryTally(); break;
            }
        }

        public static bool CanAdvance => SteamLobby.IsHost && Phase == MatchPhase.Results;

        public static void HostNextRound()
        {
            if (!CanAdvance) return;
            if (RoundIndex + 1 >= RoundCount) SteamLobby.Send("match_over");
            else SteamLobby.Send("round", new JObject { ["index"] = RoundIndex + 1 });
        }

        private static void HostTryStartVote()
        {
            if (Phase != MatchPhase.Designing || !Present.All(Submissions.ContainsKey)) return;
            var order = Submissions.Keys.Select(id => id.m_SteamID.ToString()).ToList().Shuffled();
            SteamLobby.Send("vote_start", new JObject { ["index"] = RoundIndex, ["order"] = new JArray(order) });
        }

        private static void HostTryTally()
        {
            if (Phase != MatchPhase.Voting || !Present.All(Ballots.ContainsKey)) return;
            // Borda count: with N dresses, a first place is worth N-1 points and a last place 0.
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
            foreach (var kv in points) pts[kv.Key.m_SteamID.ToString()] = kv.Value;
            SteamLobby.Send("results", new JObject
            {
                ["index"] = RoundIndex,
                ["points"] = pts,
                ["bonus"] = new JArray(bonus.Select(id => id.m_SteamID.ToString())),
            });
        }

        // ---------- setter ----------

        public static void SendBrief(BriefSpec spec)
        {
            if (!IAmSetter || Phase != MatchPhase.Briefing) return;
            SteamLobby.Send("brief", new JObject { ["index"] = RoundIndex, ["spec"] = JObject.FromObject(spec) });
        }

        // ---------- everyone ----------

        public static void SendBallot(List<CSteamID> ranking)
        {
            if (Phase != MatchPhase.Voting) return;
            SteamLobby.Send("ballot", new JObject
            {
                ["index"] = RoundIndex,
                ["ranking"] = new JArray(ranking.Select(id => id.m_SteamID.ToString())),
            });
        }

        public static bool HaveVoted => Ballots.ContainsKey(SteamLobby.Me);

        /// <summary>Called once when the versus workshop has loaded.</summary>
        public static void OnInGame()
        {
            if (Active) SteamLobby.SetMemberFlag(SteamLobby.MemberInGame, true);
        }

        /// <summary>Called every frame in the versus workshop: start a received brief once the game is ready.</summary>
        public static void InGameTick()
        {
            if (_pendingBrief == null || Round.Current != null) return;
            var spec = _pendingBrief;
            _pendingBrief = null;
            Round.Start(spec);
        }

        public static void Leave()
        {
            Phase = MatchPhase.None;
            ResetState();
            SteamLobby.SyncPresence();
            BriefWindow.Close();
            VoteWindow.Close();
            SteamLobby.SetMemberFlag(SteamLobby.MemberInGame, false);
        }

        private static CSteamID Id(JToken t) => new CSteamID(ulong.Parse((string)t));

        private static void OnMessage(CSteamID sender, string type, JObject p)
        {
            bool fromHost = sender == SteamLobby.Owner;
            bool thisRound = p != null && p["index"] != null && (int)p["index"] == RoundIndex;
            switch (type)
            {
                case "match_start" when fromHost:
                    ResetState();
                    SetterOrder = p["setterOrder"].Select(Id).ToList();
                    Phase = MatchPhase.Loading;
                    SteamLobby.SyncPresence(); // no joining mid-match
                    LobbyWindow.Close();
                    Plugin.Log.LogInfo("Match starting. Setter order: " + string.Join(", ", SetterOrder.Select(SteamLobby.Name)));
                    VersusProfile.Enter();
                    break;

                case "round" when fromHost && (int)p["index"] > RoundIndex:
                    RoundIndex = (int)p["index"];
                    ResetRound();
                    _setterName = SteamLobby.Name(Setter);
                    Phase = MatchPhase.Briefing;
                    Theme.Sound("pageTurnSound");
                    int shown = RoundIndex;
                    Fx.Wipe($"Round {RoundIndex + 1}", IAmSetter ? "Your turn to set the brief" : $"{_setterName} is setting the brief", () =>
                    {
                        if (RoundIndex != shown || Phase != MatchPhase.Briefing) return;
                        VoteWindow.Close();
                        Notify.Show(IAmSetter
                            ? $"Round {RoundIndex + 1}: your turn to set the brief!"
                            : $"Round {RoundIndex + 1}: {_setterName} is setting the brief. Thread your needles...", 5f);
                        if (IAmSetter) BriefWindow.Open();
                    });
                    if (SteamLobby.IsHost) OnMembersChanged(); // this round's setter may already be gone
                    break;

                case "brief" when sender == Setter && Phase == MatchPhase.Briefing && thisRound:
                    Phase = MatchPhase.Designing;
                    _clockStart = Time.realtimeSinceStartup;
                    _clockSeconds = SteamLobby.Settings.timeLimitMinutes * 60;
                    BriefWindow.Close();
                    // Budget and time always come from the lobby, whatever the setter's client sent.
                    _pendingBrief = p["spec"].ToObject<BriefSpec>();
                    _pendingBrief.costCap = SteamLobby.Settings.costCap;
                    _pendingBrief.timeLimitSeconds = SteamLobby.Settings.timeLimitMinutes * 60;
                    CurrentBrief = _pendingBrief;
                    Notify.Show(IAmSetter ? "Brief sent! Now sew your own." : "The brief is in your sketchbook. Get sewing!", 4f);
                    break;

                case "submitted":
                    var n = p.ToObject<SubmitNotice>();
                    if (n.round != RoundIndex || Phase != MatchPhase.Designing) break;
                    Submissions[sender] = n;
                    if (SteamLobby.IsHost) HostTryStartVote();
                    break;

                case "vote_start" when fromHost && Phase == MatchPhase.Designing && thisRound:
                    VoteOrder.Clear();
                    VoteOrder.AddRange(p["order"].Select(Id));
                    Phase = MatchPhase.Voting;
                    Notify.Show("Every dress is in. Time to vote!", 4f);
                    VoteWindow.Open();
                    break;

                case "ballot" when Phase == MatchPhase.Voting && thisRound:
                    var ranking = p["ranking"].Select(Id).ToList();
                    if (ranking.Count != VoteOrder.Count || ranking.Except(VoteOrder).Any()) break; // malformed
                    Ballots[sender] = ranking;
                    if (SteamLobby.IsHost) HostTryTally();
                    break;

                case "results" when fromHost && Phase == MatchPhase.Voting && thisRound:
                    RoundPoints.Clear();
                    foreach (var kv in (JObject)p["points"])
                    {
                        var id = new CSteamID(ulong.Parse(kv.Key));
                        RoundPoints[id] = (int)kv.Value;
                        Totals[id] = (Totals.TryGetValue(id, out int t) ? t : 0) + (int)kv.Value;
                    }
                    RoundBonus.Clear();
                    foreach (var b in p["bonus"]) RoundBonus.Add(Id(b));
                    Phase = MatchPhase.Results;
                    RecordRound();
                    VoteWindow.Open(); // now shows the results
                    break;

                case "round_skipped" when fromHost && thisRound:
                    BriefWindow.Close();
                    Notify.Show($"{_setterName} left the circle, so their round is skipped.", 5f);
                    break;

                case "match_over" when fromHost:
                    Phase = MatchPhase.Over;
                    Theme.Sound("pageTurnSound");
                    Fx.Wipe("That's the match!", "Let's see who sewed best", () => { if (Phase == MatchPhase.Over) VoteWindow.Open(); });
                    break;
            }
        }

        /// <summary>The round's top dress, kept (photo too) for the look back at the end.</summary>
        private static void RecordRound()
        {
            var spec = CurrentBrief;
            var theme = spec == null ? null : BriefLoader.Themes.FirstOrDefault(t => t.name == spec.theme);
            var style = spec?.characterStyle == null ? null : BriefLoader.CharacterStyles.FirstOrDefault(q => q.name == spec.characterStyle);
            var winner = RoundPoints.OrderByDescending(kv => kv.Value).ThenBy(kv => VoteOrder.IndexOf(kv.Key)).FirstOrDefault();
            var rec = new RoundRecord
            {
                index = RoundIndex,
                setter = _setterName,
                theme = theme != null ? theme.PrettyName : "",
                style = style != null ? $"{style.questGiverCharacter.PrettyName}: {style.PrettyName}" : null,
                winner = winner.Key,
                winnerName = SteamLobby.Name(winner.Key),
                winnerPoints = winner.Value,
            };
            if (spec?.requirements != null) rec.mustHaves.AddRange(spec.requirements.Select(BriefLoader.Describe));
            if (Photos.TryGetValue(winner.Key, out var photo)) { rec.photo = photo; Photos.Remove(winner.Key); }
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

        public static string StatusLine()
        {
            string round = $"Round {RoundIndex + 1}/{RoundCount}";
            int players = Present.Count();
            switch (Phase)
            {
                case MatchPhase.Loading: return "Waiting for everyone to arrive...";
                case MatchPhase.Briefing:
                    return $"{round}  |  " + (IAmSetter ? "You're setting the brief" : $"{_setterName} is setting the brief");
                case MatchPhase.Designing: return $"{round}  |  Dresses in: {Submissions.Count}/{players}";
                case MatchPhase.Voting: return $"{round}  |  Voting  |  Ballots in: {Ballots.Count}/{players}";
                case MatchPhase.Results: return $"{round}  |  Results" + (SteamLobby.IsHost ? "" : "  |  Waiting for the host");
                case MatchPhase.Over: return "That's the match!";
                default: return null;
            }
        }
    }
}
