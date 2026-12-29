using System;

namespace Rubezh.Preview
{
    // One instance per displayed rig, independent of simulation and IK.
    // Quantities are dimensionless until the joint-specific pose is applied.
    internal struct HeroDynamics
    {
        private struct Spring
        {
            private float x,v;

            // Closed form of x'' + 2*d*x' + (d*d + w*w)*(x - target) = 0
            // over a frame of constant input. No frame-rate-dependent Euler
            // steps or substep allocations on slow Android devices.
            public float Advance(float dt,float target,float damping,float w)
            {
                float dx=x-target;
                float c=(float)Math.Cos(w*dt);
                float s=(float)Math.Sin(w*dt)/w;
                float e=(float)Math.Exp(-damping*dt);
                x=target+e*(dx*c+(v+damping*dx)*s);
                v=e*(v*c-(damping*v+(damping*damping+w*w)*dx)*s);
                return Math.Max(-1.35f,Math.Min(1.35f,x));
            }
        }

        private Spring clasp,hem,lean,gauntlet,lining;
        internal float Gauntlet,Lining;
        private float velocity,stunClock,revive,injury,ceremony;
        private bool held,fallen,prepareRise;
        private int result;
        internal float Push,Loose,Trail,Daze,Rise,Hurt,Win,Loss;

        private static float Unit(float x) => Math.Max(0f,Math.Min(1f,x));
        private static float Smooth(float x) { x=Unit(x); return x*x*(3f-2f*x); }

        internal void Confirm(bool alive,bool ally,bool stunned,bool impact)
        {
            held=stunned && alive;
            if(!alive)
            {
                fallen=ally;
                prepareRise=false;
                injury=revive=0;
                return;
            }
            // Only a witnessed allied death can trigger the return gesture.
            // Revealing an enemy through fog never implies a respawn.
            prepareRise|=fallen && ally;
            fallen=false;
            if(impact)injury=.32f;
        }

        internal void Finish(bool won)
        {
            result=won?1:-1;
            held=false;
        }

        internal void Hide()
        {
            // Death hides the actor before respawn. Discard transient motion,
            // retaining just the allied death marker for the next Confirm.
            bool waiting=fallen;
            this=default;
            fallen=waiting;
        }

        internal void Discontinue()
        {
            velocity=Push=Loose=Trail=Hurt=Rise=0;
            clasp=hem=lean=gauntlet=lining=default;
            Gauntlet=Lining=0;
            injury=revive=0;
            prepareRise=false;
        }

        internal void Sample(float dt,float speed,float turn,float drive,float impact,
            float mass,bool continuity,bool equipment)
        {
            if(dt<=0f)return;
            if(prepareRise){revive=.74f;prepareRise=false;}
            float progress=1f-revive/.74f;
            Rise=revive>0f?(float)Math.Sin(progress*Math.PI)*(1f-progress*.65f):0f;
            revive=Math.Max(0f,revive-dt);
            float wound=1f-injury/.32f;
            Hurt=injury>0f?(float)Math.Sin(wound*2f*Math.PI)*(1f-wound):0f;
            injury=Math.Max(0f,injury-dt);
            if(held)stunClock+=dt;
            else stunClock=0f;
            Daze+=((held?1f:0f)-Daze)*(1f-(float)Math.Exp(-dt*17f));
            if(result!=0)
            {
                ceremony=Math.Min(1f,ceremony+dt*(1.55f-.35f*mass));
                Win=result>0?Smooth(ceremony):0f;
                Loss=result<0?Smooth(ceremony):0f;
            }
            if(!continuity || dt>=.12f)
            {
                velocity=speed;
                clasp=hem=lean=gauntlet=lining=default;
                Gauntlet=Lining=Push=Loose=Trail=0;
                return;
            }
            float acceleration=Math.Max(-1f,Math.Min(1f,(speed-velocity)*.52f));
            velocity+=(speed-velocity)*(1f-(float)Math.Exp(-dt*(9f-3f*mass)));
            Push=lean.Advance(dt,acceleration,17f,15f-6f*mass);
            if(!equipment)
            {
                clasp=hem=gauntlet=lining=default;
                Gauntlet=Lining=Loose=Trail=0;
                return;
            }
            float pull=.63f*turn+.44f*acceleration-.51f*drive+.54f*impact;
            Loose=clasp.Advance(dt,pull,12f+4f*mass,24f-6f*mass);
            Trail=hem.Advance(dt,pull,7f+mass,14f-5f*mass);
            // Counter-travel at the hand decays faster than the weighted
            // piping. Drive and landing keep their signs across turns.
            Gauntlet=gauntlet.Advance(dt,.66f*drive-.42f*turn-.61f*impact,
                15f-5f*mass,26f-8f*mass);
            Lining=lining.Advance(dt,.68f*Trail+.35f*Loose-.26f*acceleration,7f,9f);
        }

        internal float Sway => held?Daze*(float)Math.Sin(stunClock*6.8f):0f;
    }

    // Presented combat state, independent of Unity animation and simulation.
    // The first sample seeds a sequence, even if a hidden actor already shot.
    internal struct HeroCondition
    {
        private bool alive,charged,guarded,rooted,provoked,slowed;
        private uint lastShot,latestFrame;
        private float fatigue;
        internal int AttackForm,FallSide;
        internal float Effort,Brace,Restrained,Fury,Hindrance,ShieldBreak;

        internal void Confirm(float fraction,uint shot,uint tick,bool barrier,
            bool bound,bool taunted,bool slow,bool guard,bool damage)
        {
            bool up=fraction>0;
            // Do not infer motion across a replay cut, respawn or reveal.
            bool continuous=alive && tick>=latestFrame;
            if(continuous && up && shot>lastShot)AttackForm=(AttackForm+1)%3;
            if(!continuous || !up)AttackForm=0;
            if(continuous && !up)FallSide=(tick&1u)==0?1:-1;
            if(!continuous || !up)ShieldBreak=0f;
            else if(charged && !barrier && damage)ShieldBreak=1f;
            fatigue=up?Math.Max(0f,Math.Min(1f,(.44f-fraction)/.32f)):0f;
            lastShot=shot;
            latestFrame=tick;
            charged=barrier;
            rooted=up && bound;
            provoked=up && taunted;
            slowed=up && slow;
            guarded=up && guard;
            alive=up;
        }

        internal void Sample(float dt)
        {
            if(dt<=0f)return;
            float e=1f-(float)Math.Exp(-13f*dt);
            Effort+=(fatigue-Effort)*(1f-(float)Math.Exp(-4f*dt));
            Brace+=((guarded?1f:0f)-Brace)*e;
            Restrained+=((rooted?1f:0f)-Restrained)*e;
            Fury+=((provoked?1f:0f)-Fury)*e;
            Hindrance+=((slowed?1f:0f)-Hindrance)*e;
            ShieldBreak=Math.Max(0f,ShieldBreak-dt*3.6f);
        }
    }
}
