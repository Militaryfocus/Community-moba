using Rubezh.Simulation;
using UnityEngine;
using Status = Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;
using UtilityBlock = Rubezh.Simulation.OfflineSkirmish.UtilityBlock;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private string utilityNote;
        private float utilityNoteUntil;
        private void UtilityFeedback(UtilityBlock reason)
        {
            utilityNote=Label(reason switch
            {
                UtilityBlock.FullHealth=>"HUD_FAIL_FULL_HP",
                UtilityBlock.Cooldown=>"HUD_FAIL_RECHARGE",
                UtilityBlock.Control=>"HUD_FAIL_CONTROL",
                UtilityBlock.OutOfRange=>"HUD_FAIL_TARGET",
                UtilityBlock.Obstacle=>"HUD_FAIL_WALL",
                UtilityBlock.Shield=>"HUD_FAIL_SHIELD",
                UtilityBlock.NoAnchor=>"HUD_FAIL_ANCHOR",
                UtilityBlock.Busy=>"HUD_FAIL_BUSY",
                _=>"HUD_FAIL_ELIGIBLE"
            });
            utilityNoteUntil=Time.unscaledTime+1.6f;
        }

        private void DrawUtilityFeedback()
        {
            if(Time.unscaledTime>=utilityNoteUntil)return;
            var safe=BattleHud.SafeArea;
            var note=new Rect(safe.center.x-176*Scale,safe.yMax-205*Scale,352*Scale,34*Scale);
            BattleHud.Fill(note,new Color(.11f,.05f,.04f,.93f));
            PickerText(note,utilityNote,18,Scale,BattleHud.Amber,TextAnchor.MiddleCenter);
        }

        // Keep the original jungle artwork. Other spells use distinct symbols
        // even when a player cannot distinguish the colour of the bezel.
        private void DrawSpellDial(Rect dial,int spell,float remaining,float cycle,bool blocked)
        {
            if(spell==0)
            {
                DrawSigil(dial,ArenaPresentation.Retribution,blocked?Color.gray:BattleHud.Amber,false,remaining,cycle);
                return;
            }
            Color ink=blocked||remaining>0f?Color.gray:Color.white;
            BattleHud.Dial(dial,"",BattleHud.Amber,false,blocked||remaining>0f);
            float s=dial.width/44f,x=dial.center.x,y=dial.center.y;
            void Stroke(float a,float b,float w,float h)=>
                BattleHud.Fill(new Rect(x+a*s,y+b*s,w*s,h*s),ink);
            switch(spell)
            {
                case 1: BattleHud.Symbol(dial,"projectile",ink);break;
                case 2: // Volleys
                    Stroke(-8,-8,14,3);Stroke(-11,-1,22,3);Stroke(-8,6,14,3);break;
                case 3: BattleHud.Symbol(dial,"haste",ink);break;
                case 4: BattleHud.Symbol(dial,"heal",ink);break;
                case 5: BattleHud.Symbol(dial,"shield",ink);break;
                case 6: BattleHud.Symbol(dial,"stun",ink);break;
                case 7: BattleHud.Symbol(dial,"taunt",ink);break;
                case 8: // Gateway
                    Stroke(-9,-10,3,20);Stroke(6,-10,3,20);Stroke(-9,-10,18,3);
                    Stroke(-3,6,6,3);break;
                case 9: BattleHud.Symbol(dial,"target",ink);break;
                case 10: // Purifying light
                    BattleHud.Symbol(dial,"area",ink);
                    Stroke(-1,-12,2,24);Stroke(-12,-1,24,2);break;
                case 11: // Blink through an edge
                    BattleHud.Symbol(dial,"projectile",ink);
                    Stroke(-10,-8,2,16);Stroke(11,-8,2,16);break;
            }
            if(remaining<=0f)return;
            int slice=ArenaPresentation.RemainingSlice(remaining,cycle);
            if(slice>0 && cooldownMask!=null)
                GUI.DrawTextureWithTexCoords(dial,cooldownMask,new Rect((slice%8)*.125f,(slice/8)*.125f,.125f,.125f));
            BattleHud.Recharge(dial,slice);
            BattleHud.Text(dial,Mathf.CeilToInt(remaining).ToString(),Mathf.RoundToInt(16*s),Color.white);
        }

        private void DrawSignalDial(TacticalSignalKind kind)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var b=MapSignalButton(kind);
            BattleHud.Dial(b,"",BattleMinimap.SignalColor(kind),minimap.ArmedSignal==kind);
            BattleHud.Text(new Rect(b.x,b.y+5*Scale,b.width,27*Scale),BattleMinimap.SignalGlyph(kind),
                Mathf.RoundToInt(23*Scale),Color.white);
            PickerText(new Rect(b.x,b.y+30*Scale,b.width,18*Scale),SignalName(kind),13,Scale,
                Color.white,TextAnchor.MiddleCenter);
        }

        private void DrawAttackMode(Rect button,bool pressed,bool structure)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var tint=pressed?BattleHud.Amber:BattleHud.Cyan;
            BattleHud.Dial(button,"",tint,pressed);
            var icon=BattleHud.Centered(button.center-new Vector2(0,8*Scale),36*Scale);
            if(structure)
            {
                float x=icon.center.x,y=icon.center.y,s=Scale;
                BattleHud.Fill(new Rect(x-7*s,y-4*s,14*s,12*s),tint);
                for(int i=-1;i<=1;i++)
                    BattleHud.Fill(new Rect(x+(i*7-2)*s,y-9*s,4*s,6*s),tint);
                BattleHud.Fill(new Rect(x-2*s,y+2*s,4*s,6*s),new Color(.02f,.06f,.10f));
                BattleHud.Fill(new Rect(x-9*s,y+8*s,18*s,2*s),tint);
            }
            else BattleHud.Symbol(icon,"target",tint);
            BattleHud.Text(new Rect(button.x,button.center.y+3*Scale,button.width,17*Scale),
                Label(structure?"UNITY_FIGHT_TOWER":"UNITY_FIGHT_FINISH"),Mathf.RoundToInt(12*Scale),Color.white);
        }

        private void DrawAimCancel()
        {
            if(Event.current.type!=EventType.Repaint)return;
            var button=CancelAimButton;
            bool cancel=OverAimCancel();
            BattleHud.Dial(button,"",Red,cancel);
            var color=cancel?Color.white:new Color(1f,.73f,.64f);
            BattleHud.Text(new Rect(button.x,button.y+4*Scale,button.width,44*Scale),"×",
                Mathf.RoundToInt(39*Scale),color);
            BattleHud.Text(new Rect(button.center.x-54*Scale,button.center.y+1*Scale,108*Scale,22*Scale),
                Label("UNITY_FIGHT_CANCEL"),Mathf.RoundToInt(13*Scale),color);
        }

        // All numbers here belong to the local player. A death camera can
        // change its subject without ever substituting that hero's vitals.
        private int lastHP=-1,lastMaximum,lastShield,lastRespawn=-1;
        private string healthLine,respawnLine;
        private string PoolName(SkillPool kind)=>Label(kind==SkillPool.Mana?"PLAN_MANA":kind==SkillPool.Energy?"PLAN_ENERGY":"PLAN_CHARGE");
        private int lastReserve=-1;
        private SkillPool lastPool;
        private string reserveLine;
        private void DrawResourceBar(Rect line,float s,SkillPool pool,float points,float limit)
        {
            if(pool!=SkillPool.None)
            {
                int value=Mathf.FloorToInt(points);
                if(pool!=lastPool||value!=lastReserve)
                {
                    lastReserve=value;lastPool=pool;
                    reserveLine=PoolName(pool)+"   "+value+" / "+Mathf.RoundToInt(limit);
                }
                var meter=new Rect(line.x,line.y-23*s,line.width,21*s);
                var fill=meter;
                fill.width*=Mathf.Clamp01(value/limit);
                BattleHud.Fill(meter,new Color(.02f,.06f,.10f,.92f));
                BattleHud.Fill(fill,pool==SkillPool.Mana?new Color(.095f,.29f,.63f):pool==SkillPool.Energy?
                    new Color(.15f,.38f,.26f):new Color(.56f,.31f,.10f));
                PickerText(meter,reserveLine,14,s,Color.white,TextAnchor.MiddleCenter);
            }
        }
        private void DrawFightVitals()
        {
            if(ReadOnlyView)return;
            var me=sim.PlayerAt(playerIndex);
            var safe=BattleHud.SafeArea;
            float s=Scale;
            if(!me.Alive)
            {
                int seconds=Mathf.CeilToInt(Mathf.Max(0,(float)me.RespawnAt-sim.TickIndex)/MatchMotion.TickRate);
                if(lastRespawn!=seconds)
                {
                    lastRespawn=seconds;
                    respawnLine=Label("UNITY_FIGHT_RESPAWN").Replace("{0}",seconds.ToString());
                }
                var panel=new Rect(safe.center.x-183*s,safe.yMax-104*s,366*s,82*s);
                BattleHud.Fill(panel,new Color(.024f,.05f,.09f,.94f));
                BattleHud.Fill(new Rect(panel.x,panel.y,panel.width,2*s),BattleHud.Amber);
                int subject=CameraSubjectIndex;
                bool watching=subject!=playerIndex && sim.PlayerAt(subject).Alive;
                var clock=panel;
                if(watching)clock.height=50*s;
                BattleHud.Text(clock,respawnLine,Mathf.RoundToInt(23*s),BattleHud.Amber);
                if(watching)
                    BattleHud.Text(new Rect(panel.x,panel.y+47*s,panel.width,26*s),
                        resultNames[subject],Mathf.RoundToInt(17*s),BattleHud.Cyan);
                return;
            }

            var status=sim.VisualStatus(playerIndex);
            string key=(status&Status.Stun)!=0?"UNITY_FIGHT_STUN":
                (status&Status.Taunt)!=0?"UNITY_FIGHT_TAUNT":
                (status&Status.Root)!=0?"UNITY_FIGHT_ROOT":
                (status&Status.Slow)!=0?"UNITY_FIGHT_SLOW":null;
            int hp=Mathf.CeilToInt(me.Health),maximum=Mathf.CeilToInt(sim.MaxHealth(playerIndex));
            int shield=Mathf.CeilToInt(me.Shield);
            if(hp!=lastHP||maximum!=lastMaximum||shield!=lastShield)
            {
                lastHP=hp;lastMaximum=maximum;lastShield=shield;
                healthLine=shield>0?$"{hp}/{maximum}  +{shield}":$"{hp}/{maximum}";
            }
            var line=new Rect(safe.center.x-135*s,safe.yMax-115*s,270*s,28*s);
            BattleHud.Fill(line,new Color(.02f,.06f,.10f,.92f));
            DrawResourceBar(line,s,sim.ResourceKind(playerIndex),sim.ResourceAmount(playerIndex),sim.ResourceLimit(playerIndex));
            var amount=line;
            if(key!=null)
            {
                amount.width=145*s;
                var warning=new Rect(amount.xMax,line.y,line.width-amount.width,line.height);
                BattleHud.Fill(warning,new Color(.41f,.085f,.055f,.93f));
                BattleHud.Text(warning,Label(key),Mathf.RoundToInt(15*s),Color.white);
            }
            BattleHud.Text(amount,healthLine,Mathf.RoundToInt(16*s),
                shield>0?new Color(.74f,.95f,1f):hp<=maximum*.25f?new Color(1f,.59f,.48f):new Color(.73f,1f,.57f));
        }
    }
}
