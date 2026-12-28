using System;
using System.Collections.Generic;
using System.Globalization;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    // Bounded summaries, independent of both replay binary versions and hero
    // order in the catalog. Only a human player's finished solo games enter it.
    internal readonly struct MatchSummary
    {
        public const int Limit=8;
        public readonly string Hero;
        public readonly ArenaRole Position;
        public readonly int Outcome,Seconds,Kills,Deaths,Assists,Gold,Plan;
        internal MatchSummary(string hero,ArenaRole position,int outcome,int seconds,int kills,int deaths,int assists,int gold,int plan)
        {
            Hero=hero;Position=position;Outcome=outcome;Seconds=seconds;
            Kills=kills;Deaths=deaths;Assists=assists;Gold=gold;Plan=plan;
        }
        private string Pack()=>FormattableString.Invariant(
            $"{Hero}|{(int)Position}|{Outcome}|{Seconds}|{Kills}|{Deaths}|{Assists}|{Gold}|{Plan}");
        internal string Prepend(string old)
        {
            string value=Pack();
            int remaining=Limit-1;
            foreach(var entry in Read(old))
            {
                if(remaining--==0)break;
                value+="\n"+entry.Pack();
            }
            return value;
        }
        internal static List<MatchSummary> Read(string data)
        {
            var list=new List<MatchSummary>(Limit);
            if(string.IsNullOrEmpty(data)||data.Length>4096)return list;
            foreach(string line in data.Split('\n'))
            {
                var parts=line.Split('|');
                if(parts.Length!=9||parts[0].Length==0||parts[0].Length>48)continue;
                int[] v=new int[8];
                bool ok=true;
                for(int i=0;i<v.Length;i++)
                    if(!int.TryParse(parts[i+1],NumberStyles.None,CultureInfo.InvariantCulture,out v[i]))
                    {ok=false;break;}
                if(!ok||v[0]>4||v[1]>2||v[2]>1800||v[3]>9999||v[4]>9999||v[5]>9999)continue;
                list.Add(new MatchSummary(parts[0],(ArenaRole)v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7]));
                if(list.Count==Limit)break;
            }
            return list;
        }
    }

    // One instance per match. A release left over from combat must never
    // click the play-again button that appears under the attack thumb.
    internal sealed class MatchConclusion
    {
        // A spectator sees the victorious team, independent of the local seat.
        internal static int Medal(string outcome) => outcome switch
        {
            "RESULT_WIN" or "UNITY_VIEW_BLUE_WIN" or "UNITY_VIEW_RED_WIN" => 0,
            "RESULT_LOSE" => 1,
            "RESULT_DRAW" => 2,
            _ => 3
        };
        private bool started, ready;
        private double unlockAt;

        public bool AcceptInput(double now, bool pressed)
        {
            if (ready) return true;
            if (!started)
            {
                started = true;
                unlockAt = now + .32;
            }
            if (pressed) unlockAt = System.Math.Max(unlockAt, now + .12);
            ready = !pressed && now >= unlockAt;
            return ready;
        }

        public static string Outcome(int? winner, int localTeam, bool watching)
        {
            if (!winner.HasValue) return "RESULT_DRAW";
            if (watching) return winner == 0 ? "UNITY_VIEW_BLUE_WIN" : "UNITY_VIEW_RED_WIN";
            return winner == localTeam ? "RESULT_WIN" : "RESULT_LOSE";
        }

        public static string Next(bool playback, bool spectator) =>
            playback ? "UNITY_END_RESTART" : spectator ? "UNITY_END_WATCH" : "RESULT_BTN_AGAIN";
    }
}
