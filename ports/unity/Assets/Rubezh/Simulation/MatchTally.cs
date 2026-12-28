#nullable enable
using System;

namespace Rubezh.Simulation
{
    internal sealed class MatchTally
    {
        private readonly int[] teams, kills, deaths, assists, last;
        private readonly double[] damage;
        private readonly ulong[,] hit,support;
        private readonly uint killWindow, assistWindow;
        private readonly int[] helpers;
        public MatchTally(int[] teams, uint killWindow, uint assistWindow)
        {
            this.teams = (int[])teams.Clone();
            this.killWindow = killWindow; this.assistWindow = assistWindow;
            int n = teams.Length;
            kills = new int[n]; deaths = new int[n]; assists = new int[n]; last = new int[n]; helpers = new int[n];
            damage = new double[n]; hit = new ulong[n,n]; support=new ulong[n,n];
            Array.Fill(last, -1);
        }

        public (int Kills, int Deaths, int Assists, long Damage) Snapshot(int hero) =>
            (kills[hero], deaths[hero], assists[hero], (long)Math.Round(damage[hero], MidpointRounding.AwayFromZero));

        public void Support(int ally,int helper,uint tick)
        {
            if(ally!=helper&&teams[helper]==teams[ally])support[ally,helper]=(ulong)tick+1;
        }

        public void HitHero(int victim, int source, float damageAfterMitigation, float applied, uint tick)
        {
            if (source < 0 || teams[victim] == teams[source]) return;
            if (damageAfterMitigation > 0f && !float.IsInfinity(damageAfterMitigation))
                damage[source] += damageAfterMitigation;
            if (!(applied > 0f) || float.IsInfinity(applied)) return;
            hit[victim, source] = (ulong)tick + 1UL;
            last[victim] = source;
        }

        public (int Killer, ArraySegment<int> Helpers) Death(int victim, int finisher, uint tick)
        {
            int killer = finisher >= 0 && teams[finisher] != teams[victim] ? finisher : -1;
            if (killer < 0 && last[victim] >= 0 && Recent(victim, last[victim], tick, killWindow)) killer = last[victim];
            deaths[victim]++;
            if (killer >= 0) kills[killer]++;
            int count = 0;
            for (int source = 0; source < teams.Length; ++source)
            {
                ulong helped=killer<0?0:support[killer,source];
                bool recentSupport=helped!=0&&helped<=(ulong)tick+1&&(ulong)tick+1-helped<=assistWindow;
                if (killer >= 0 && source != killer && (recentSupport||Recent(victim, source, tick, assistWindow)))
                {
                    assists[source]++;
                    helpers[count++] = source;
                }
                hit[victim, source] = 0;
                support[victim,source]=0;
            }
            last[victim] = -1;
            return (killer, new ArraySegment<int>(helpers, 0, count));
        }

        private bool Recent(int victim, int source, uint tick, uint window)
        {
            ulong mark = hit[victim, source], now = (ulong)tick + 1UL;
            return mark != 0 && now >= mark && now - mark <= window;
        }
    }
}
