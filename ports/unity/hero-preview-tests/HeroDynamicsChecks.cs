using Rubezh.Preview;

internal static class HeroDynamicsChecks
{
    internal static void Run()
    {
        int count=0;
        void Require(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("Hero dynamics "+name);
            count++;
        }

        foreach(float mass in new[]{.16f,.53f,.74f,.93f,1f})
        {
            HeroDynamics reference=default;
            foreach(int hz in new[]{30,60,90,120})
            {
                var rig=new HeroDynamics();
                float dt=1f/hz;
                void Tick(float speed=0f,float turn=0f,bool equipment=true) =>
                    rig.Sample(dt,speed,turn,0,0,mass,true,equipment);
                for(int i=0;i<hz/3;i++)Tick(turn:1);
                if(hz==30)reference=rig;
                Require(Math.Abs(reference.Trail-rig.Trail)<.0001f &&
                    Math.Abs(reference.Loose-rig.Loose)<.0001f,"same turn at different frame rates");
                float trail=rig.Trail;
                rig.Sample(0,7,1,1,1,mass,true,true);
                Require(rig.Trail==trail,"pause holds sampled pose");
                for(int i=0;i<hz;i++)
                {
                    rig.Sample(dt,7,i%2==0?1:-1,1,1,mass,true,true);
                    Require(Math.Abs(rig.Trail)<=1.35f && Math.Abs(rig.Loose)<=1.35f,"bounded motion");
                    if(i==2)Require(rig.Push>0f,"accelerating");
                }
                for(int i=0;i<hz/10;i++)Tick();
                Require(rig.Push<0f,"braking");
                Tick(equipment:false);
                Require(rig.Trail==0 && rig.Loose==0,"motion setting");
                rig.Sample(dt,5,1,1,1,mass,true,true);
                rig.Sample(dt,0,0,0,0,mass,false,true);
                Require(rig.Trail==0 && rig.Loose==0 && rig.Push==0,"cut or teleport");
                rig.Sample(.4f,5,1,1,1,mass,true,true);
                Require(rig.Trail==0 && rig.Loose==0 && rig.Push==0,"long stall");
                rig.Confirm(true,true,true,true);
                for(int i=0;i<hz/10;i++)Tick();
                Require(rig.Hurt>0 && rig.Daze>.7f && rig.Sway>0f,"stun and impact");
                rig.Confirm(true,true,false,false);
                for(int i=0;i<hz;i++)Tick();
                Require(rig.Hurt==0 && rig.Daze<.0001f,"resume");
                foreach(bool ally in new[]{false,true})
                {
                    rig.Confirm(false,ally,false,false);
                    rig.Hide();
                    rig.Confirm(true,ally,false,false);
                    for(int i=0;i<hz/5;i++)Tick();
                    Require((rig.Rise>.4f)==ally,"no false enemy respawn");
                    for(int i=0;i<hz;i++)Tick();
                    Require(rig.Rise==0,"return settles");
                }
                foreach(bool won in new[]{true,false})
                {
                    rig.Hide();
                    rig.Finish(won);
                    for(int i=0;i<hz;i++)Tick();
                    Require(won?rig.Win==1 && rig.Loss==0:rig.Loss==1 && rig.Win==0,"result pose");
                }
            }
        }
        foreach(int hz in new[]{24,30,60,90,120})
        {
            var state=new HeroCondition();
            float dt=1f/hz;
            void Present(uint tick,uint shot,float hp=1f,bool guard=false,bool hurt=false) =>
                state.Confirm(hp,shot,tick,guard,guard,guard,guard,guard,hurt);
            Present(150,145);
            Require(state.AttackForm==0,"reveal seeds without firing");
            for(uint i=1;i<=6;i++)
            {
                Present(150+10*i,150+10*i);
                Present(151+10*i,150+10*i);
                Require(state.AttackForm==i%3,"one variant per confirmed shot");
            }
            Present(221,220,.1f,true);
            for(int j=0;j<hz;j++)state.Sample(dt);
            Require(Math.Abs(state.Effort-.9816844f)<.00001f,"same low health envelope across frame rates");
            Require(state.Brace>.99f && state.Restrained>.99f && state.Fury>.99f &&
                state.Hindrance>.99f,"confirmed guard and control");
            Present(222,220,.1f);
            Require(state.ShieldBreak==0,"shield expiry is silent");
            Present(223,220,.1f,true);
            Present(224,220,.05f,false,true);
            state.Sample(0);
            Require(state.ShieldBreak==1f && state.Fury>.99f,"pause holds shield and control");
            Present(225,220);
            for(int j=0;j<hz*2;j++)state.Sample(dt);
            Require(state.ShieldBreak==0 && state.Brace<.0001f && state.Restrained<.0001f &&
                state.Fury<.0001f && state.Hindrance<.0001f && state.Effort<.001f,"lift control and heal");
            Present(229,220,0f);
            Present(230,220,0f);
            Require(state.FallSide==-1,"fall does not change direction midway");
            Present(260,255);
            Require(state.AttackForm==0,"no simulated attack on respawn");
            Present(264,255,0f);
            Require(state.FallSide==1,"second direction");
            Present(320,312);
            Present(329,329);
            Present(111,107);
            Require(state.AttackForm==0 && state.ShieldBreak==0,"rewind does not play an old shot");
        }
        Console.WriteLine($"HERO_DYNAMICS_OK checks={count}");
    }
}
