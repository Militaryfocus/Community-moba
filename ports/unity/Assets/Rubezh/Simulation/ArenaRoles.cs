using System;
using System.Collections.Generic;

namespace Rubezh.Simulation
{
    public enum ArenaRole { Exp, Gold, Mid, Jungle, Roam }

    // Class and map position are distinct concepts. This first authored draft
    // assigns one appropriate class to each of five positions, without duplicates.
    public static class ArenaRoles
    {
        public static ArenaRole ForClass(string heroClass) => heroClass switch
        {
            "fighter" => ArenaRole.Exp,
            "marksman" => ArenaRole.Gold,
            "mage" => ArenaRole.Mid,
            "assassin" => ArenaRole.Jungle,
            "tank" or "support" => ArenaRole.Roam,
            _ => throw new ArgumentException("Unknown hero class: " + heroClass, nameof(heroClass))
        };

        // For each role choose the first eligible candidate, except the selected
        // human hero always owns its eligible position. Output is by roster slot.
        public static int[] Draft(IReadOnlyList<string> classes, IReadOnlyList<int> candidates,
            int preferred = -1, int preferredSlot = 2)
        {
            if (preferredSlot < 0 || preferredSlot >= 5 || preferred >= classes.Count || preferred < -1)
                throw new ArgumentOutOfRangeException(nameof(preferred));
            var selected = new int[5];
            Array.Fill(selected, -1);
            if (preferred >= 0) selected[(int)ForClass(classes[preferred])] = preferred;
            foreach (int candidate in candidates)
            {
                if (candidate < 0 || candidate >= classes.Count) throw new ArgumentOutOfRangeException(nameof(candidates));
                var role = (int)ForClass(classes[candidate]);
                if (selected[role] < 0) selected[role] = candidate;
            }
            foreach (int value in selected)
                if (value < 0) throw new ArgumentException("Draft lacks a required map role.", nameof(candidates));
            if (preferred >= 0)
            {
                int from = (int)ForClass(classes[preferred]);
                (selected[from], selected[preferredSlot]) = (selected[preferredSlot], selected[from]);
            }
            return selected;
        }

        public static bool CanBan(IReadOnlyList<string> classes,IReadOnlyList<int> candidates,int pick,int ban)
        {
            if(ban<0 || ban>=classes.Count || ban==pick)return false;
            bool available=false, replacement=false;
            foreach(int id in candidates)
            {
                if(id==ban)available=true;
                else if(ForClass(classes[id])==ForClass(classes[ban]))replacement=true;
            }
            return available&&replacement;
        }

        // Build a new offline draft from this match's seed. Keep the player's
        // choice and avoid mirror picks whenever a second hero fills the role.
        // The simulation still receives a concrete roster, also stored on tape.
        public static int[] DraftMatch(IReadOnlyList<string> classes, IReadOnlyList<int> candidates,
            int seed, int preferred, int preferredSlot, int ban = -1)
        {
            if (ban != -1 && !CanBan(classes,candidates,preferred,ban))
                throw new ArgumentException("Cannot ban your pick or remove a required position.",nameof(ban));
            var available = new List<int>(candidates.Count);
            foreach (int candidate in candidates) if (candidate!=ban) available.Add(candidate);
            var order = available.ToArray();
            var random = new Random(seed);
            for (int i=order.Length-1; i>0; i--)
            {
                int j=random.Next(i+1);
                (order[i],order[j])=(order[j],order[i]);
            }
            int[] allies=Draft(classes,order,preferred,preferredSlot);
            var opponents=new int[order.Length];
            int next=0;
            foreach (int id in order)
                if (Array.IndexOf(allies,id)<0) opponents[next++]=id;
            foreach (int id in order)
                if (Array.IndexOf(allies,id)>=0) opponents[next++]=id;
            int[] foes=Draft(classes,opponents);
            var result=new int[allies.Length+foes.Length];
            allies.CopyTo(result,0);
            foes.CopyTo(result,allies.Length);
            return result;
        }

        // Offline vacancy: the least played position on this device. A tie
        // keeps the first preference instead of rotating a player's pick.
        public static ArenaRole SeatFor(ArenaRole primary,ArenaRole alternate,IReadOnlyList<int> completed)
        {
            if((uint)primary>4||(uint)alternate>4||completed.Count!=5)
                throw new ArgumentOutOfRangeException(nameof(primary));
            return completed[(int)primary]<=completed[(int)alternate]?primary:alternate;
        }

        // The coach controls the blue picks and sees one answer at a time.
        // Never replace a locked pick, even if a mirror is unavoidable.
        public sealed class DraftTable
        {
            private readonly IReadOnlyList<string> classes;
            private readonly int[] roster, order;
            private readonly int ban;
            public int Round { get; private set; }
            public bool Complete=>Round==5;
            public int Slot(int turn)=>order[turn];
            public int Pick(int turn,bool opponent)=>opponent?
                (turn<Round?roster[5+(int)ForClass(classes[roster[Slot(turn)]])]:-1):
                (turn<=Round?roster[Slot(turn)]:-1);
            public DraftTable(IReadOnlyList<string> classes,IReadOnlyList<int> pool,int seed,int pick,int slot,int ban=-1)
            {
                this.classes=classes;
                this.ban=ban;
                roster=DraftMatch(classes,pool,seed,pick,slot,ban);
                order=new int[5];
                order[0]=slot;
                int next=1;
                for(int i=0;i<5;i++)if(i!=slot)order[next++]=i;
                candidates=new List<int>(pool);
            }
            private readonly List<int> candidates;
            public bool Choose(int id)
            {
                if(Complete||Round==0||id==ban||!candidates.Contains(id))return false;
                int index=Slot(Round),old=roster[index];
                if(ForClass(classes[id])!=ForClass(classes[old]))return false;
                int enemy=5+(int)ForClass(classes[old]);
                if(roster[enemy]==id)roster[enemy]=old;
                roster[index]=id;
                return true;
            }
            public void Confirm()
            {
                if(Complete)throw new InvalidOperationException("Draft is locked.");
                Round++;
            }
            public int[] Roster()=>Complete?(int[])roster.Clone():throw new InvalidOperationException("Finish the draft.");
        }

        // Lanes are world-relative: both factions contest the same XP and
        // gold routes. The two other roles can rotate instead of owning a wave.
        internal static int Route(ArenaRole role) => role switch
        {
            ArenaRole.Exp => 0,
            ArenaRole.Gold => 2,
            _ => 1,
        };
    }
}
