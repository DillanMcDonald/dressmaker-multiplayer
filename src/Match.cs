using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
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
            SteamLobby.Changed += OnMembersChanged;
            Round.Submitted += OnLocalSubmitted;
        }

        private static void ResetState()
        {
            RoundIndex = -1;
            JudgeOrder.Clear();
            Submissions.Clear();
            _pendingBrief = null;
            _judgeName = "";
            _clockSeconds = 0;
        }

        // Round clock, shared by everyone (the judge too). Starts when the brief arrives.
        private static float _clockStart;
        private static int _clockSeconds;

        /// <summary>Time left in a timed round. Designers follow their own round, which auto-submits at zero.</summary>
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
            SteamLobby.SyncPresence();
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
                    SteamLobby.SyncPresence(); // no joining mid-match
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
                        ? $"Round {RoundIndex + 1}: you're the judge. Time to write the brief!"
                        : $"Round {RoundIndex + 1}: {_judgeName} is writing the brief. Thread your needles...", 5f);
                    if (IAmJudge) JudgeBriefWindow.Open();
                    break;

                case "brief" when sender == Judge && Phase == MatchPhase.Briefing && (int)p["index"] == RoundIndex:
                    Phase = MatchPhase.Designing;
                    _clockStart = Time.realtimeSinceStartup;
                    _clockSeconds = SteamLobby.Settings.timeLimitMinutes * 60;
                    JudgeBriefWindow.Close();
                    if (IAmJudge) Notify.Show("Brief sent! The others are hard at work.", 4f);
                    else
                    {
                        // Budget and time always come from the lobby, whatever the judge's client sent.
                        _pendingBrief = p["spec"].ToObject<BriefSpec>();
                        _pendingBrief.costCap = SteamLobby.Settings.costCap;
                        _pendingBrief.timeLimitSeconds = SteamLobby.Settings.timeLimitMinutes * 60;
                    }
                    break;

                case "submitted":
                    var n = p.ToObject<SubmitNotice>();
                    if (n.round != RoundIndex || sender == Judge) break;
                    Submissions[sender] = n;
                    if (Submissions.Count >= DesignerCount)
                    {
                        Phase = MatchPhase.AllSubmitted;
                        Notify.Show("Every dress is in!", 4f);
                    }
                    break;

                case "match_over" when fromHost:
                    Phase = MatchPhase.Over;
                    Notify.Show("Everyone's had a turn judging. That's the match!", 6f);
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
                case MatchPhase.Loading: return "Waiting for everyone to arrive...";
                case MatchPhase.Briefing: return $"{round}  |  {judge}  |  Writing the brief";
                case MatchPhase.Designing: return $"{round}  |  {judge}  |  Submitted {Submissions.Count}/{DesignerCount}";
                case MatchPhase.AllSubmitted:
                    return $"{round}  |  Every dress is in!" + (SteamLobby.IsHost ? "" : "  |  Waiting for the host");
                case MatchPhase.Over: return "That's the match! (Final podium coming soon)";
                default: return null;
            }
        }
    }
}
