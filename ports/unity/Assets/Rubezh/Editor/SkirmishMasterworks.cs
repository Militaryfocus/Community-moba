using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private sealed partial class Regalia
        {
            // One extra skinned layer for the wearer's own hero. All ornamental
            // blades use the same release joints as the original weapons.
            public void Masterwork(string id,Mesh mesh,Matrix4x4[] bind)
            {
                if(id=="granit")BreakwaterCrown();
                if(id=="mgla")CinderMoon();
                if(id=="asteria")Occultation();
                SaveSkin(mesh.name,mesh,bind,3200);
            }

            private void BreakwaterCrown()
            {
                Color bronze=C(0x9f542d,.65f),kelp=C(0x103034,.4f),verdigris=C(0x087572,.52f);
                Color opal=C(0x39ffe1,.98f),salt=C(0xd0ffff,.88f);
                On("Head");
                // Deep sea helm. A trident above the existing brow, with a
                // translucent-looking bead of light between each pair of fins.
                Quill(V(0,1607,168),V(0,1781,218),V(0,1968,42),X,57,32,kelp,bronze,gold);
                Gem(V(0,1718,194),31,71,22,verdigris,opal,salt);
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(s*45,1599,174),V(s*191,1694,181),V(s*192,1907,-65),Y,57,30,kelp,verdigris,gold);
                    Flute(V(s*20,1650,187),V(s*117,1695,179),V(s*174,1855,7),14,11,3,bronze,gold,salt);
                    On(s<0?"UpperArm.L":"UpperArm.R");
                    for(int j=0;j<4;j++)
                    {
                        var basePt=V(s*(289+57*j),1461-33*j,81-15*j);
                        var end=V(s*(451+125*j),1873-111*j,-233+71*j);
                        var bow=V(s*(433+97*j),1618-53*j,332-30*j);
                        Quill(basePt,bow,end,Y,115-j*10,82,kelp,j%2==0?bronze:verdigris,gold);
                        var gem=Bezier(basePt,bow,end,.42f)+Z*61;
                        Gem(gem,23,54,23,kelp,opal,salt);
                        Quill(basePt-Z*83,bow-Z*284,end-Z*68,Y,97,46,kelp,verdigris,bronze);
                    }
                    On("Chest");
                    for(int j=0;j<3;j++)
                        Quill(V(s*30,1246-57*j,314-j*14),V(s*163,1332-27*j,324-j*17),
                            V(s*337,1478-j*89,119),Y,54,33,kelp,bronze,gold);
                    On("Hips");
                    Silk(V(s*111,896,248),V(s*186,691,336),V(s*187,378,287),88,kelp,verdigris,gold);
                    On("Head");
                }
                On("Chest");
                Arc(V(0,1264,333),X,Y,103,23,0,360,bronze,gold,16);
                Gem(V(0,1264,354),63,114,42,kelp,opal,salt);
                On("Hand.L");
                var anvil=V(-439,1006,513);
                for(int s=-1;s<=1;s+=2)
                {
                    Arc(anvil+X*(224*s),Y,Z,227,29,0,360,bronze,opal,16);
                    for(int j=-1;j<=1;j++)
                    {
                        var root=anvil+V(s*180,j*102,114);
                        Quill(root,root+V(s*129,30*j,140),root+V(s*184,82*j,198),
                            Y,53,43,bronze,verdigris,salt);
                    }
                }
                On("Hand.R");
                var heel=V(575,469,385);
                for(int s=-1;s<=1;s+=2)
                    Quill(heel,heel+V(283*s,-56,94*s),heel+V(193*s,328,90*s),Y,
                        68,40,bronze,verdigris,opal);
                Gem(heel+Z*81,49,116,31,kelp,opal,salt);
            }

            private void CinderMoon()
            {
                Color coal=C(0x21182b,.42f), ashSilk=C(0x514761), ember=C(0xfd5f33,.97f);
                Color red=C(0xc02e34,.58f),peach=C(0xffcc9c,.91f);
                On("Head");
                Arc(V(0,1695,-175),X,Y,293,26,129,282,ashSilk,ember,22);
                Gem(V(0,1684,186),31,76,15,red,ember,peach);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    for(int j=0;j<3;j++)
                        Quill(V(32*s,1656+j*12,156),V(s*(158+22*j),1664+j*44,166),
                            V(s*(253-39*j),1706+139*j,-99),Y,44,31,coal,j==2?red:ashSilk,ember);
                    On("CapeTop");
                    for(int j=0;j<3;j++)
                        Quill(V(s*(115+31*j),1324,-69),V(s*(222+j*38),1462,-330),
                            V(s*(374+74*j),1629-121*j,-421),X,83,36,coal,red,silver);
                    On("CapeHem");
                    for(int j=0;j<3;j++)
                    {
                        var root=V((64+76*j)*s,973,-286);
                        var bow=V((93+j*143)*s,629,-562);
                        var tip=V((102+235*j)*s,140+174*j,-602);
                        Silk(root,bow,tip,96,coal,j==1?red:ashSilk,ember);
                        Quill(root,bow-Z*70,tip+V(41*s,-69,-42),X,48,20,coal,red,peach);
                    }
                    On("Chest");
                    Quill(V(4*s,1163,225),V(198*s,1195,249),V(311*s,1454,31),Y,69,32,coal,red,ember);
                    Gem(V(118*s,1266,213),21,47,19,red,ember,peach);
                    On(s<0?"Claw.L":"Claw.R");
                    var grip=V(385*s,s<0?1112:1146,s<0?298:240);
                    var tip2=V(610*s,1624,781);
                    Quill(grip,grip+V(204*s,-155,486),tip2,Y,117,43,coal,red,peach);
                    Quill(grip+Y*15,grip+V(272*s,-93,457),tip2+Y*54,Y,33,31,coal,ashSilk,ember);
                    for(int j=0;j<3;j++)
                    {
                        var origin=grip+V(s*(104+35*j),-5,123+119*j);
                        Quill(origin,origin+V(s*154,67,0),origin+V(s*165,149,37),Y,44,22,coal,red,ember);
                        Gem(origin+X*(97*s),19,32,23,red,ember,peach);
                    }
                }
            }

            private void Occultation()
            {
                Color shadow=C(0x171535,.46f), heliotrope=C(0x613084,.59f),dawn=C(0xff8bab,.98f);
                Color mauve=C(0x97448a), roseGold=C(0xe88762,.67f);
                On("head");
                var disk=V(0,1998,-126);
                Arc(disk,X,Y,242,14,0,360,roseGold,sun,32);
                Arc(disk+Y*14,X,Y,209,9,119,302,heliotrope,dawn,26);
                for(int i=0;i<11;i++)
                {
                    float f=-.8f+i*.47416f;
                    var r=X*Mathf.Cos(f)+Y*Mathf.Sin(f);
                    var p=disk+r*242;
                    var width=Y*Mathf.Cos(f)-X*Mathf.Sin(f);
                    Quill(p-r*12,p+r*58+Z*19,p+r*(i==5?152:i%2==0?48:93),width,
                        31,18,shadow,heliotrope,roseGold);
                    Gem(p+Z*13,13,21,10,mauve,dawn,sun);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    On("head");
                    Quill(V(s*20,2053,90),V(s*106,2124,135),V(s*139,2213,5),X,
                        28,16,shadow,mauve,roseGold);
                    On(s<0?"upper_arm.L":"upper_arm.R");
                    for(int i=0;i<4;i++)
                        Quill(V(s*189,1754-24*i,-17),V(s*(278+i*28),1806-i*13,-172),
                            V(s*(358+i*31),2031-i*78,-274),Y,59,38,shadow,heliotrope,i%2==0?dawn:roseGold);
                    On(s<0?"cape_L_2":"cape_R_2");
                    for(int j=0;j<2;j++)
                    {
                        var top=V(s*(93+j*120),1098,-149);
                        var end=V(s*(194+255*j),244+j*172,-318);
                        Silk(top,V(s*(171+j*167),683,-313),end,99,shadow,mauve,roseGold);
                        Gem(end-Z*11,25,61,23,heliotrope,dawn,pearl);
                    }
                    On("chest");
                    Quill(V(0,1563,109),V(s*142,1691,199),V(179*s,1797,16),X,
                        39,20,shadow,heliotrope,roseGold);
                }
                Gem(V(0,1675,156),22,56,22,mauve,dawn,sun);
                On("crystal");
                var moon=V(458,1875,66);
                Arc(moon,X,Y,188,23,126,287,shadow,roseGold,21);
                Arc(moon,X,Y,138,9,-85,212,heliotrope,dawn,18);
                Gem(moon+Z*16,58,136,35,shadow,heliotrope,dawn);
                for(int i=-1;i<=1;i++)Gem(moon+X*(i*64)+Y*(215-i*i*54),18,38,14,mauve,dawn,sun);
            }
        }
    }
}
