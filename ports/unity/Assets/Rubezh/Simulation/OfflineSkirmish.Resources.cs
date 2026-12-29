#nullable enable
using System;
using System.IO;

namespace Rubezh.Simulation
{
    public enum SkillPool : byte { None, Mana, Energy, Charge }

    public sealed partial class OfflineSkirmish
    {
        private struct SkillReserve
        {
            internal SkillPool Pool;
            internal float Amount;
            internal uint RefundReady;
        }
        private SkillReserve[] reserves=Array.Empty<SkillReserve>();
        private static SkillPool PoolFor(string id)=>id switch
                {
                    "omela" or "iskra" or "asteria" or "tikhon"=>SkillPool.Mana,
                    "mgla" or "klin"=>SkillPool.Energy,
                    "lada" or "gorn"=>SkillPool.Charge,
                    _=>SkillPool.None
                };
        private void PrepareReserves()
        {
            reserves=new SkillReserve[PlayerCount];
            for(int i=0;i<reserves.Length;i++)
            {
                reserves[i].Pool=PoolFor(HeroKey(i));
                RefillSkillPool(i);
            }
        }
        public SkillPool ResourceKind(int i)=>(uint)i<(uint)reserves.Length&&(Training==null||Training.Battle!=null||Training.Retreat!=null)?reserves[i].Pool:SkillPool.None;
        public float ResourceLimit(int i)=>PoolLimit(rules,ResourceKind(i));
        private static float PoolLimit(LoadoutRules rules,SkillPool pool)=>pool switch
        {
            SkillPool.Mana=>rules.mana,
            SkillPool.Energy=>rules.energy,
            SkillPool.Charge=>rules.max_charges,
            _=>0f
        };
        public float ResourceAmount(int i)=>ResourceKind(i)==SkillPool.None?0:reserves[i].Amount;
        private void RefillSkillPool(int i)
        {
            if(i>=reserves.Length)return;
            reserves[i].Amount=reserves[i].Pool==SkillPool.Charge?0:ResourceLimit(i);
            reserves[i].RefundReady=0;
        }
        private static float BaseCost(LoadoutRules rules,SkillPool pool,int slot)=>pool switch
            {
                SkillPool.Mana=>rules.mana_cost[slot],
                SkillPool.Energy=>rules.energy_cost[slot],
                _=>0f
            };
        private float ReserveCost(int i,int slot)
        {
            float baseCost=BaseCost(rules,ResourceKind(i),slot);
            return baseCost>0&&Neutrals?.PurpleUntil(i)>TickIndex?baseCost*rules.purple_cost:baseCost;
        }
        public bool CanFundSkill(int i,int button)=>(uint)i<(uint)PlayerCount&&button>=1&&button<=3&&
            ResourceAmount(i)>=ReserveCost(i,button-1);
        private bool EmpoweredCast(int i)=>ResourceKind(i)==SkillPool.Charge&&reserves[i].Amount>=rules.max_charges;
        private float ChargePower(int i)=>EmpoweredCast(i)?1f+rules.charge_power:1f;
        private void PayCast(int i,int slot)
        {
            var pool=ResourceKind(i);
            if(pool==SkillPool.None)return;
            ref var reserve=ref reserves[i];
            if(Training?.Battle is {} c&&i==humanIndex&&pool!=SkillPool.Charge)
                c.Spent+=ReserveCost(i,slot);
            if(pool==SkillPool.Charge)reserve.Amount=EmpoweredCast(i)?0:reserve.Amount+1;
            else reserve.Amount=Math.Max(0f,reserve.Amount-ReserveCost(i,slot));
        }
        private void RecoverEnergy(int i)
        {
            if(ResourceKind(i)!=SkillPool.Energy||TickIndex<reserves[i].RefundReady)return;
            ref var reserve=ref reserves[i];
            float before=reserve.Amount;
            reserve.Amount=Math.Min(rules.energy,reserve.Amount+rules.energy_on_hit);
            if(Training?.Battle is {} c&&i==humanIndex&&reserve.Amount>before)
            {
                c.Recovered+=reserve.Amount-before;
                c.RefundTick=TickIndex;
            }
            reserve.RefundReady=TickIndex+SecondsToTicks(rules.refund_interval);
        }
        private void UpdateReserve(int i)
        {
            var pool=ResourceKind(i);
            if(pool!=SkillPool.Mana&&pool!=SkillPool.Energy)return;
            float limit=ResourceLimit(i);
            ref var reserve=ref reserves[i];
            if(reserve.Amount>=limit)return;
            float perSecond=pool==SkillPool.Mana?rules.mana_recovery:rules.energy_recovery;
            if(AtFountain(i))perSecond+=limit*rules.fountain_recovery;
            float before=reserve.Amount;
            reserve.Amount=Math.Min(limit,reserve.Amount+perSecond/MatchMotion.TickRate);
            if(Training?.Battle is {} c&&i==humanIndex)c.Regen+=reserve.Amount-before;
        }
        private void WriteReserve(BinaryWriter w,int i)
        {
            w.Write((int)ResourceKind(i));
            if(i>=reserves.Length)return;
            w.Write(reserves[i].Amount);w.Write(reserves[i].RefundReady);
        }
    }
}

