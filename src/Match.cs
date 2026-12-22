using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
using Newtonsoft.Json.Linq;
using Steamworks;

namespace DressmakerVersus
{
    internal enum MatchPhase { None, Loading, Briefing, Designing, AllSubmitted, Over }

    public class SubmitNotice
    {
        public int round;
        public int objectivesMet;
        public int objectivesTotal;
        public bool allMet;
        public int goldSpent;
    }

    /// <summary>
    /// Match flow. The lobby host decides (judge order, when a round begins); everyone follows lobby chat
    /// messages, including the sender, which handles its own messages immediately. Judging/ranking and the
    /// final screen arrive in the next milestone; for now the host advances once every dress is in.
    /// </summary>
    internal static class Match
    {
        public static MatchPhase Phase { get; private set; } = MatchPhase.None;
        public static bool Active => Phase != MatchPhase.None;
        public static List<CSteamID> JudgeOrder { get; private set; } = new List<CSteamID>();
        public static int RoundIndex { get; private set; } = -1;
        public static CSteamID Judge => RoundIndex >= 0 && RoundIndex < JudgeOrder.Count ? JudgeOrder[RoundIndex] : CSteamID.Nil;
        public static bool IAmJudge => Judge == SteamLobby.Me;
        public static Dictionary<CSteamID, SubmitNotice> Submissions { get; } = new Dictionary<CSteamID, SubmitNotice>();
        public static int DesignerCount => JudgeOrder.Count - 1;

        private static BriefSpec _pendingBrief;
        private static string _judgeName = "";

        public static void Hook()
        {
            SteamLobby.MessageReceived += OnMessage;
            SteamLobby.MembersChanged += OnMembersChanged;
            Round.Submitted += OnLocalSubmitted;
        }

        private static void ResetState()
        {
            RoundIndex = -1;
            JudgeOrder.Clear();
            Submissions.Clear();
            _pendingBrief = null;
            _judgeName = "";
        }

        // ---------- host ----------

        public static string LaunchBlocker()
        {
            var members = SteamLobby.Members;
            if (members.Count < Plugin.MinPlayers) return $"Need at least {Plugin.MinPlayers} players ({members.Count} in lobby)";
            var notReady = members.Where(m => !m.ready).Select(m => m.name).ToList();
            return notReady.Count > 0 ? "Waiting for: " + string.Join(", ", notReady) : null;
        }

        public static void HostLaunch()
        {
            var order = SteamLobby.Members.Select(m => m.id.m_SteamID.ToString()).ToList().Shuffled();
            SteamLobby.Send("match_start", new JObject { ["judgeOrder"] = new JArray(order) });
        }

        /// <summary>Host starts round 1 once every player has loaded into the versus workshop.</summary>
        private static void OnMembersChanged()
        {
            if (!SteamLobby.IsHost || Phase != MatchPhase.Loading) return;
            if (JudgeOrder.All(id => SteamLobby.Find(id)?.inGame == true))
                SteamLobby.Send("round", new JObject { ["index"] = 0 });
        }

        public static void HostNextRound()
        {
            if (!SteamLobby.IsHost || Phase != MatchPhase.AllSubmitted) return;
            if (RoundIndex + 1 >= JudgeOrder.Count) SteamLobby.Send("match_over");
            else SteamLobby.Send("round", new JObject { ["index"] = RoundIndex + 1 });
        }

        // ---------- judge ----------

        public static void JudgeSendBrief(BriefSpec spec)
        {
            if (!IAmJudge || Phase != MatchPhase.Briefing) return;
            SteamLobby.Send("brief", new JObject { ["index"] = RoundIndex, ["spec"] = JObject.FromObject(spec) });
        }

        // ---------- everyone ----------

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
            JudgeBriefWindow.Close();
            SteamLobby.SetMemberFlag(SteamLobby.MemberInGame, false);
        }

        private static void OnMessage(CSteamID sender, string type, JObject p)
        {
            bool fromHost = sender == SteamLobby.Owner;
            switch (type)
            {
                case "match_start" when fromHost:
                    ResetState();
                    JudgeOrder = p["judgeOrder"].Select(t => new CSteamID(ulong.Parse((string)t))).ToList();
                    Phase = MatchPhase.Loading;
                    SteamLobby.SetJoinable(false); // no joining mid-match; also drops the friends-list invite
                    LobbyWindow.Close();
                    Plugin.Log.LogInfo("Match starting. Judge order: " + string.Join(", ", JudgeOrder.Select(SteamLobby.Name)));
                    VersusProfile.Enter();
                    break;

                case "round" when fromHost && (int)p["index"] > RoundIndex:
                    RoundIndex = (int)p["index"];
                    Submissions.Clear();
                    _pendingBrief = null;
                    _judgeName = SteamLobby.Name(Judge);
                    Phase = MatchPhase.Briefing;
                    Notify.Show(IAmJudge
                        ? $"Round {RoundIndex + 1}: you are the judge! Write the brief."
                        : $"Round {RoundIndex + 1}: {_judgeName} is judging and writing the brief...", 5f);
                    if (IAmJudge) JudgeBriefWindow.Open();
                    break;

                case "brief" when sender == Judge && Phase == MatchPhase.Briefing && (int)p["index"] == RoundIndex:
                    Phase = MatchPhase.Designing;
                    JudgeBriefWindow.Close();
                    if (IAmJudge) Notify.Show("Brief sent. Designers are working...", 4f);
                    else _pendingBrief = p["spec"].ToObject<BriefSpec>();
                    break;

                case "submitted":
                    var n = p.ToObject<SubmitNotice>();
                    if (n.round != RoundIndex || sender == Judge) break;
                    Submissions[sender] = n;
                    if (Submissions.Count >= DesignerCount)
                    {
                        Phase = MatchPhase.AllSubmitted;
                        Notify.Show("All dresses are in!", 4f);
                    }
                    break;

                case "match_over" when fromHost:
                    Phase = MatchPhase.Over;
                    Notify.Show("Everyone has judged. Match over!", 6f);
                    break;
            }
        }

        private static void OnLocalSubmitted(SubmissionResult r, string dir)
        {
            if (Phase != MatchPhase.Designing) return;
            SteamLobby.Send("submitted", new SubmitNotice
            {
                round = RoundIndex,
                objectivesMet = r.objectivesMet,
                objectivesTotal = r.objectivesTotal,
                allMet = r.allObjectivesMet,
                goldSpent = r.goldSpent,
            });
        }

        public static string StatusLine()
        {
            string round = $"Round {RoundIndex + 1}/{JudgeOrder.Count}";
            string judge = "Judge: " + (IAmJudge ? "YOU" : _judgeName);
            switch (Phase)
            {
                case MatchPhase.Loading: return "Loading players...";
                case MatchPhase.Briefing: return $"{round}  |  {judge}  |  Writing brief";
                case MatchPhase.Designing: return $"{round}  |  {judge}  |  Submitted {Submissions.Count}/{DesignerCount}";
                case MatchPhase.AllSubmitted:
                    return $"{round}  |  All dresses in  |  Judging screen: next update" + (SteamLobby.IsHost ? "  |  F6: next round" : "");
                case MatchPhase.Over: return "Match over! Final screen: next update";
                default: return null;
            }
        }
    }
}
