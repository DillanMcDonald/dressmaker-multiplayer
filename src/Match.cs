using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;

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
    /// Match flow. The lobby host decides (judge order, when a round begins); everyone else follows
    /// lobby chat messages. Judging/ranking and the final screen arrive in the next milestone;
    /// for now the host can advance to the next judge once every dress is in.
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
        private static bool _hooked;
        private static int _announced = -1;

        public static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            SteamLobby.MessageReceived += OnMessage;
            Round.Submitted += OnLocalSubmitted;
        }

        // ---------- host ----------

        public static string LaunchBlocker(int minPlayers)
        {
            var members = SteamLobby.Members();
            if (members.Count < minPlayers) return $"Need at least {minPlayers} players ({members.Count} in lobby)";
            var notReady = members.Where(m => !SteamLobby.GetMemberFlag(m, SteamLobby.MemberReady)).ToList();
            if (notReady.Count > 0) return "Waiting for: " + string.Join(", ", notReady.Select(SteamLobby.Name));
            return null;
        }

        public static void HostLaunch()
        {
            var order = SteamLobby.Members().OrderBy(_ => Random.value).Select(m => m.m_SteamID.ToString()).ToList();
            SteamMatchmaking.SetLobbyJoinable(SteamLobby.Lobby, false);
            SteamLobby.Send("match_start", new JObject { ["judgeOrder"] = new JArray(order) });
        }

        /// <summary>Called every frame on the host while a match runs.</summary>
        public static void HostTick()
        {
            if (!SteamLobby.IsHost) return;
            if (Phase == MatchPhase.Loading)
            {
                bool allIn = JudgeOrder.All(m => SteamLobby.GetMemberFlag(m, SteamLobby.MemberInGame));
                if (allIn && _announced != RoundIndex + 1)
                {
                    _announced = RoundIndex + 1;
                    SteamLobby.Send("round", new JObject { ["index"] = _announced });
                }
            }
        }

        public static void HostNextRound()
        {
            if (!SteamLobby.IsHost || Phase != MatchPhase.AllSubmitted) return;
            if (_announced != RoundIndex) return; // already advancing
            _announced = RoundIndex + 1;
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

        /// <summary>Called every frame once the versus profile is loaded and prepared.</summary>
        public static void InGameTick()
        {
            if (!Active) return;
            if (!SteamLobby.GetMemberFlag(SteamLobby.Me, SteamLobby.MemberInGame))
                SteamLobby.SetMemberFlag(SteamLobby.MemberInGame, true);

            if (_pendingBrief != null && Round.Current == null)
            {
                var spec = _pendingBrief;
                _pendingBrief = null;
                Round.Start(spec);
            }
        }

        public static void Leave()
        {
            Phase = MatchPhase.None;
            RoundIndex = -1;
            _announced = -1;
            JudgeOrder.Clear();
            Submissions.Clear();
            _pendingBrief = null;
            JudgeBriefWindow.Close();
            SteamLobby.SetMemberFlag(SteamLobby.MemberInGame, false);
        }

        private static void OnMessage(CSteamID sender, string type, JObject p)
        {
            bool fromHost = sender == SteamMatchmaking.GetLobbyOwner(SteamLobby.Lobby);
            switch (type)
            {
                case "match_start" when fromHost:
                    JudgeOrder = p["judgeOrder"].Select(t => new CSteamID(ulong.Parse((string)t))).ToList();
                    RoundIndex = -1;
                    _announced = -1;
                    Submissions.Clear();
                    Phase = MatchPhase.Loading;
                    LobbyWindow.Close();
                    Plugin.Log.LogInfo("Match starting. Judge order: " + string.Join(", ", JudgeOrder.Select(SteamLobby.Name)));
                    VersusProfile.Enter();
                    break;

                case "round" when fromHost:
                    RoundIndex = (int)p["index"];
                    Submissions.Clear();
                    _pendingBrief = null;
                    Phase = MatchPhase.Briefing;
                    Notify.Show(IAmJudge
                        ? $"Round {RoundIndex + 1}: you are the judge! Write the brief."
                        : $"Round {RoundIndex + 1}: {SteamLobby.Name(Judge)} is judging and writing the brief...", 5f);
                    if (IAmJudge) JudgeBriefWindow.Open();
                    break;

                case "brief" when sender == Judge && (int)p["index"] == RoundIndex:
                    Phase = MatchPhase.Designing;
                    JudgeBriefWindow.Close();
                    if (!IAmJudge)
                        _pendingBrief = p["spec"].ToObject<BriefSpec>();
                    else
                        Notify.Show("Brief sent. Designers are working...", 4f);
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
            if (!Active || Phase != MatchPhase.Designing) return;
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
            if (!Active) return null;
            string round = RoundIndex >= 0 ? $"Round {RoundIndex + 1}/{JudgeOrder.Count}" : "Starting";
            string judge = Judge != CSteamID.Nil ? $"Judge: {(IAmJudge ? "YOU" : SteamLobby.Name(Judge))}" : "";
            switch (Phase)
            {
                case MatchPhase.Loading: return "Loading players...";
                case MatchPhase.Briefing: return $"{round}  |  {judge}  |  Writing brief";
                case MatchPhase.Designing: return $"{round}  |  {judge}  |  Submitted {Submissions.Count}/{DesignerCount}";
                case MatchPhase.AllSubmitted:
                    return $"{round}  |  All dresses in  |  Judging screen: next update" +
                           (SteamLobby.IsHost ? "  |  F6: next round" : "");
                case MatchPhase.Over: return "Match over! Final screen: next update  |  F9: back to title";
                default: return null;
            }
        }
    }
}
