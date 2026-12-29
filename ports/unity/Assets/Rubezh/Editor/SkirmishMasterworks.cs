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
                switch(id)
                {
                    case "granit": BreakwaterCrown(); break;
                    case "asteria": Occultation(); break;
                    case "mgla": CinderMoon(); break;
                    case "iskra": StormImperial(); break;
                    case "ratibor": RedCourt(); break;
                    case "strizh": ForestKing(); break;
                    case "omela": BriarRose(); break;
                    case "gorn": LavaHeart(); break;
                    case "lada": Aurora(); break;
                    case "tikhon": Zenith(); break;
                    case "veya": CloudWing(); break;
                    case "klin": BloodSpectre(); break;
                }
                SaveSkin(mesh.name,mesh,bind,3200);
            }

            // The gear is authored in the rig's original millimetre space.
            // New pieces follow the existing weapon, cloak and bracer tracks.
            private void StormImperial()
            {
                var velvet=C(0x2d1659);var violet=C(0x7944c4,.44f);var charge=C(0xcb94ff,.98f);
                On("Head");
                Gem(V(0,1694,145),34,59,24,violet,charge,pearl);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    for(int i=0;i<3;i++)
                        Quill(V(17*s,1652,123),V((90+i*23)*s,1700,135),
                            V((135+i*42)*s,1902-i*37,-37-i*52),Y,37,22,violet,gold,charge);
                    On("Mantle");
                    for(int i=0;i<5;i++)
                    {
                        var root=V(133*s,1360-i*51,-132);
                        var bend=V((512+i*15)*s,1450-i*105,-417);
                        var tip=V((827-i*51)*s,1956-i*201,-489+i*9);
                        Quill(root,bend,tip,Y,76-i*6,28,velvet,violet,charge);
                        Flute(root+Z*32,bend+Z*64,tip,8,19,3,gold,charge,pearl);
                    }
                    On("Chest");
                    for(int i=0;i<4;i++)
                        Quill(V(15*s,1357-i*66,187),V(141*s,1300-i*42,257),
                            V(245*s,1449-i*74,81),Y,56,25,velvet,violet,gold);
                    On("SkirtFront");
                    Silk(V(119*s,904,184),V(193*s,645,327),V(230*s,301,223),89,velvet,violet,gold);
                }
                On("Astrolabe");
                var hub=V(-473,1354,375);
                Arc(hub,X,Y,277,19,0,360,violet,gold,24);
                for(int i=0;i<6;i++)
                {
                    float f=i*Mathf.PI/3;
                    var r=V(Mathf.Sin(f),Mathf.Cos(f),0);
                    var tangent=V(r.y,-r.x,0);
                    Quill(hub+r*125,hub+r*206+tangent*161,hub+r*305,tangent,46,19,velvet,violet,charge);
                    Gem(hub+r*277,26,38,31,gold,charge,ice);
                }
                On("Core");Gem(hub+Z*55,84,143,36,violet,charge,pearl);
            }

            private void RedCourt()
            {
                var wine=C(0x580821);var silk=C(0xb61c37);var enamel=C(0xff5634,.94f);
                On("head");
                Arc(V(0,1925,-38),X,Z,154,26,0,360,brass,gold,18);
                for(int i=-3;i<=3;i++)
                {
                    float a=i*.42f;var basePt=V(Mathf.Sin(a)*146,1890,Mathf.Cos(a)*157+12);
                    Quill(basePt,basePt+Y*83+Z*48,basePt+V(i*38,215-15*Mathf.Abs(i),-31),
                        X,48,33,wine,gold,sun);
                    Gem(basePt+Y*67+Z*32,22,32,14,wine,enamel,pearl);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    On(s<0?"pauldron.L":"pauldron.R");
                    for(int i=0;i<4;i++)
                        Quill(V(354*s,1610-i*55,36),V(508*s,1607-i*34,299),
                            V((782-i*63)*s,1850-i*140,-123),Y,93,42,wine,i%2==0?gold:silk,sun);
                    On("hem");
                    Silk(V(209*s,1160,-206),V(485*s,720,-448),V(398*s,132,-511),183,wine,silk,gold);
                    On("tabard");
                    Silk(V(91*s,928,199),V(123*s,550,277),V(108*s,256,247),85,wine,silk,gold);
                }
                On("shield");
                var hub=V(-591,1225,673);
                Arc(hub,X,Y,282,30,0,360,wine,gold,28);
                for(int i=0;i<12;i++)
                {
                    float a=i*Mathf.PI/6;var r=V(Mathf.Cos(a),Mathf.Sin(a),0);
                    Quill(hub+r*61,hub+r*229+Z*69,hub+r*(i%3==0?367:252),
                        V(r.y,-r.x,0),57,24,wine,silk,gold);
                }
                Gem(hub+Z*65,74,129,42,gold,enamel,sun);
                On("spear");
                for(int s=-1;s<=1;s+=2)
                    Quill(V(609,1150,302),V(609+s*139,1310,347),V(609+s*88,1490,293),X,46,21,wine,gold,enamel);
            }

            private void ForestKing()
            {
                var shade=C(0x062b28);var leaf=C(0x12934e,.46f);var dew=C(0x78ffad,.98f);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    Flute(V(s*91,1622,51),V(s*266,1755,74),V(s*189,2020,-169),37,27,5,shade,gold,dew);
                    for(int i=0;i<3;i++)
                        Quill(V(s*173,1703+58*i,49-55*i),V(s*(215+37*i),1741+38*i,73-53*i),
                            V(s*(306+41*i),1852+28*i,-99*i),Y,37,18,shade,leaf,dew);
                    Shoulder(s);
                    for(int i=0;i<5;i++)
                        Quill(V(s*258,1401-i*31,77),V(s*379,1527-i*39,151-i*23),
                            V(s*(619-i*40),1692-i*112,-252),Y,76,41,shade,leaf,i%2==0?dew:gold);
                    On("CapeHem");
                    for(int i=0;i<3;i++)
                        Silk(V(s*(82+62*i),1100,-307),V(s*(111+121*i),723,-573),
                            V(s*(61+157*i),159+149*i,-552),94,shade,leaf,gold);
                    On("Bow");
                    var grip=V(-439,1099,364);var tip=V(-505,1096+697*s,437);
                    Quill(grip,grip+V(-152,417*s,393),tip,X,93,43,shade,leaf,gold);
                    for(int i=1;i<=5;i++)
                    {
                        var q=Bezier(grip,grip+V(-152,417*s,393),tip,i/6f);
                        Quill(q,q+V(-155,72*s,131),q+V(-191,196*s,-51),X,42,19,shade,leaf,dew);
                        Gem(q+Z*42,21,34,17,gold,dew,pearl);
                    }
                }
                On("Arrow");
                Quill(V(-298,1136,315),V(-383,1136,522),V(-547,1136,767),Y,49,26,leaf,dew,sun);
            }

            private void BriarRose()
            {
                var thorn=C(0x250e37);var vine=C(0x39874b);var poison=C(0xf055b8,.96f);
                void Orchid(Vector3 center,float size)
                {
                    for(int i=0;i<6;i++)
                    {
                        float a=i*Mathf.PI/3;
                        var r=V(Mathf.Cos(a),Mathf.Sin(a),0);
                        Quill(center,center+(r+Z)*(.52f*size),center+r*size-Z*(.15f*size),
                            V(r.y,-r.x,0),size*.29f,size*.16f,thorn,garnet,poison);
                    }
                    Gem(center+Z*(.25f*size),size*.21f,size*.29f,size*.16f,vine,poison,sun);
                }
                On("Head");
                Arc(V(0,1688,6),X,Z,151,23,0,360,thorn,vine,20);
                for(int i=-3;i<=3;i++)
                {
                    float a=i*.47f;var root=V(141*Mathf.Sin(a),1687,146*Mathf.Cos(a));
                    Quill(root,root+V(i*39,133,67),root+V(31*i,274-41*Mathf.Abs(i),-92),X,38,19,thorn,vine,poison);
                }
                Orchid(V(113,1692,105),108);
                for(int s=-1;s<=1;s+=2)
                {
                    Shoulder(s);
                    Orchid(V(s*286,1406,142),165);
                    On("MantleHem");
                    for(int i=0;i<3;i++)
                    {
                        var p=V(s*(67+i*88),959,-208);var tip=V(s*(282+i*89),147+i*193,-364);
                        Flute(p,p+V(236*s,-326,-293),tip,61,23,9,thorn,vine,gold);
                        Quill(p,p+V(26*s,-526,-157),tip,X,67,41,thorn,vine,poison);
                    }
                }
                On("Staff");
                var orb=V(457,1748,247);
                Arc(orb,X,Y,243,21,0,360,vine,gold,22);
                for(int i=0;i<9;i++)
                {
                    float a=i*2*Mathf.PI/9;
                    var r=V(Mathf.Cos(a),Mathf.Sin(a),0);
                    Quill(orb+r*231,orb+r*317+Z*94,orb+r*376,V(-r.y,r.x,0),51,33,thorn,vine,poison);
                }
                On("Seed");Orchid(orb+Z*94,194);
            }

            private void LavaHeart()
            {
                var coal=C(0x180f24,.54f);var slag=C(0x542639,.38f);var magma=C(0xff5716,1);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    Quill(V(s*84,1674,67),V(s*235,1724,151),V(s*183,2028,-134),X,87,46,coal,slag,magma);
                    Shoulder(s);
                    for(int i=0;i<6;i++)
                    {
                        var p=V(s*296,1522-i*32,98-i*33);
                        var tip=V(s*(569+i*25),1812-i*83,-102-i*34);
                        Quill(p,p+V(s*226,102,246),tip,Y,102-i*6,69,coal,slag,magma);
                        Flute(p+Z*48,p+V(s*232,78,314),tip,7,17,5,magma,sun,magma);
                    }
                    On("ApronHem");
                    Silk(V(s*90,829,249),V(s*151,641,354),V(s*158,271,286),109,coal,slag,magma);
                    On(s<0?"Fore.L":"Fore.R");
                    Arc(V(395*s,1098,124),X,Z,144,31,0,360,coal,magma,16);
                }
                On("Hammer");
                var hub=V(653,1614,553);
                Arc(hub,X,Y,174,26,0,360,coal,magma,18);
                Gem(hub+Z*51,124,159,85,slag,magma,sun);
                for(int s=-1;s<=1;s+=2)
                for(int i=-2;i<=2;i++)
                {
                    var p=hub+V(239*s,69*s+66*i,-97);
                    Quill(p,p+V(110*s,16*i,56),p+V(128*s,44*i,-118),Y,51,67,coal,slag,magma);
                }
            }

            private void Aurora()
            {
                var blue=C(0x253866);var pelt=C(0xc8e5fb);var north=C(0x66ffde,.95f);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    Quill(V(s*57,1656,107),V(s*154,1765,175),V(s*196,1958,-67),X,94,49,blue,pelt,pearl);
                    Quill(V(s*101,1681,137),V(s*152,1778,175),V(s*178,1902,8),X,37,24,blue,azure,north);
                    Shoulder(s);
                    for(int j=0;j<7;j++)
                    {
                        var p=V(s*(183+29*j),1471-16*j,103-j*24);
                        Quill(p,p+V(s*124,103,166),p+V(s*173,-128-j*11,14-j*39),
                            X,92-j*4,51,blue,pelt,j%2==0?pearl:north);
                    }
                    On("CapeHem");
                    for(int j=0;j<5;j++)
                        Quill(V(s*(26+54*j),1051,-255),V(s*(131+65*j),706,-581),
                            V(s*(85+93*j),124+j*162,-466),X,114,49,blue,pelt,pearl);
                    On(s<0?"Claw.L":"Claw.R");
                    var grip=V(385*s,1104,253);
                    Cab(grip,117,129,161,blue,pelt,pearl);
                    for(int j=-2;j<=2;j++)
                    {
                        var knuckle=grip+V(j*33,43,105);
                        Quill(knuckle,knuckle+V(106*s,261,283),knuckle+V(j*46+151*s,121,435-j*j*32),
                            X,36,32,blue,north,ice);
                    }
                }
            }

            private void Zenith()
            {
                var alabaster=C(0xfff1cf,.42f);var sunbeam=C(0xffcd48,1);
                void SunWheel(Vector3 hub,float size)
                {
                    Arc(hub,X,Y,size,size*.068f,0,360,gold,alabaster,28);
                    for(int i=0;i<12;i++)
                    {
                        float a=i*Mathf.PI/6;var r=V(Mathf.Sin(a),Mathf.Cos(a),0);
                        Quill(hub+r*(size*.89f),hub+r*(size*1.28f)+Z*32,
                            hub+r*(size*(i%3==0?1.67f:1.28f)),V(r.y,-r.x,0),
                            size*.10f,size*.066f,brass,gold,sunbeam);
                    }
                }
                On("Head");SunWheel(V(0,1678,-229),258);
                On("Staff");SunWheel(V(441,1723,319),231);
                Gem(V(441,1723,396),84,123,33,brass,sunbeam,pearl);
                for(int s=-1;s<=1;s+=2)
                {
                    Shoulder(s);
                    for(int i=0;i<4;i++)
                        Quill(V(s*241,1421-i*49,24),V(s*398,1456-i*36,187),
                            V(s*(617-i*34),1596-i*108,-163),Y,86,33,gold,alabaster,sunbeam);
                    On("CapeHem");
                    Silk(V(s*133,911,-225),V(s*248,655,-477),V(s*287,181,-396),172,gold,alabaster,sunbeam);
                }
                On("Lantern");
                Arc(V(-402,846,298),X,Z,196,19,0,360,gold,sunbeam,20);
                Gem(V(-402,838,473),47,96,24,gold,sunbeam,pearl);
            }

            private void CloudWing()
            {
                var lapis=C(0x254285);var cloud=C(0xcfe8ff);var prism=C(0x61e8ff,1);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    for(int i=0;i<3;i++)
                        Quill(V(79*s,1766,131),V(s*(161+i*31),1857,121-i*46),
                            V(s*(279+i*28),1988-i*71,-132-i*43),Y,44,21,lapis,cloud,prism);
                    On("Cloak");
                    for(int i=0;i<7;i++)
                    {
                        var p=V(123*s,1432-i*47,-146);
                        Quill(p,p+V(346*s,195,-261),V(s*(785-i*53),1903-i*181,-448),
                            Y,81,39,lapis,cloud,i%2==0?gold:prism);
                        Flute(p,p+V(312*s,160,-211),V(s*(785-i*53),1903-i*181,-448),
                            12,9,2,lapis,prism,pearl);
                    }
                    On("Hand.L");
                    var grip=V(-346,1016,284);
                    Quill(grip,grip+V(-166,466*s,407),grip+V(-17,757*s,-59),X,74,46,lapis,prism,pearl);
                    for(int j=0;j<4;j++)
                    {
                        var notch=grip+V(-58,(173+85*j)*s,171);
                        Quill(notch,notch+V(-124,149*s,66),notch+V(-243+j*37,311*s,-103),
                            X,42,29,lapis,cloud,prism);
                    }
                }
                On("Chest");Gem(V(0,1358,187),55,122,42,gold,prism,pearl);
            }

            private void BloodSpectre()
            {
                var black=C(0x141128,.43f);var wine=C(0x620d36);var blood=C(0xff2354,.99f);
                On("Head");Gem(V(0,1784,161),41,89,27,black,blood,pearl);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    Quill(V(s*13,1662,188),V(s*94,1636,208),V(s*142,1691,48),Y,64,26,black,wine,silver);
                    Quill(V(s*69,1750,142),V(s*207,1813,164),V(s*194,2082,-233),X,63,38,black,wine,blood);
                    On("Hem");
                    for(int j=0;j<4;j++)
                    {
                        var p=V(s*(44+51*j),1047,-275);
                        Quill(p,p+V(261*s,-454,-384),p+V((88+j*56)*s,-921+173*j,-399),
                            X,81,43,black,wine,blood);
                    }
                    On("Chest");
                    for(int j=0;j<4;j++)
                        Quill(V(0,1346-j*79,184),V(128*s,1368-j*59,259),
                            V(s*254,1490-j*74,43),Y,67,26,black,wine,j==0?blood:silver);
                    On(s<0?"Hand.L":"Hand.R");
                    var hilt=V(346*s,1016,334);var edge=V(594*s,1236,1250);
                    Quill(hilt,hilt+V(62*s,-96,528),edge,Y,82,37,black,wine,blood);
                    Flute(hilt+Y*43,hilt+V(163*s,-44,679),edge,18,23,2,black,blood,pearl);
                    for(int j=0;j<4;j++)
                    {
                        var saw=hilt+V(31*j*s,-49,173+j*139);
                        Quill(saw,saw+V(155*s,88,43),saw+V(217*s,211,119),Y,41,24,black,wine,blood);
                        Gem(saw+X*(91*s),21,34,27,wine,blood,pearl);
                    }
                }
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
                // Pressure chamber and barbed lance sit on the animated
                // hook hand. The projectile still obeys its original radius.
                Flute(anvil-Z*133,anvil+Z*134,anvil+Z*393,67,48,42,kelp,bronze,gold);
                Quill(anvil+Z*201,anvil+Z*436,anvil+Z*654,X,81,39,verdigris,opal,salt);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    var barb=anvil+Z*534;
                    Quill(barb,barb+V(sign*172,11,-185),barb+V(sign*174,-7,-354),Y,
                        32,37,bronze,verdigris,gold);
                    Flute(barb,barb+V(sign*123,24,-176),barb+V(sign*172,9,-314),
                        8,14,4,opal,salt,opal);
                }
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
