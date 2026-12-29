using System.Collections.Generic;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Keep the original texture sets and submeshes on both painted
        // models. Each masterwork has its own woven Vanguard material.
        private static void FitFinery(SkirmishView view,string[] roster,Material dye)
        {
            view.portraitFinery=new Mesh[roster.Length];
            view.epochFinery=new Mesh[roster.Length];
            view.fineryMaterial=dye;
            view.epochFabrics=new Material[roster.Length];
            view.epochPortraits=new Texture2D[roster.Length];
            var painting=ReadPainting("HeroPortraitsHD");
            try{ FitCostumes(view,roster,dye,painting); }
            finally{ Object.DestroyImmediate(painting); }
        }

        private static void FitCostumes(SkirmishView view,string[] roster,Material dye,Texture2D painting)
        {
            for(int i=0;i<roster.Length;i++)
            {
                string id=roster[i];
                int prior=System.Array.IndexOf(roster,id);
                if(prior!=i)
                {
                    view.portraitFinery[i]=view.portraitFinery[prior];
                    view.epochFinery[i]=view.epochFinery[prior];
                    view.epochFabrics[i]=view.epochFabrics[prior];
                    view.epochPortraits[i]=view.epochPortraits[prior];
                    view.avatars[i]=view.avatars[prior];
                    continue;
                }
                var source=SkirmishView.FinerySource(view.avatars[i]);
                if(source==null)throw new BuildFailedException("No costume source for "+id);
                var bones=source.bones;
                var bind=source.sharedMesh.bindposes;
                if(bind.Length!=bones.Length || System.Array.Exists(bones,b=>b==null))
                    throw new BuildFailedException("Incomplete costume skeleton "+id);
                var names=System.Array.ConvertAll(bones,b=>b.name);
                Mesh Garment(bool portrait)
                {
                    var mesh=new Mesh{name=(portrait?"Portrait-":"Battle-")+id};
                    var maker=new Regalia(names,System.Array.Empty<Vector3>(),System.Array.Empty<Vector3>(),
                        System.Array.Empty<Color32>(),System.Array.Empty<BoneWeight>(),new List<int>());
                    maker.Sew(id,mesh,bind,portrait);
                    return SaveVanguardMesh(mesh);
                }
                view.portraitFinery[i]=Garment(true);
                {
                    var mesh=new Mesh{name="Mastery-"+id};
                    var maker=new Regalia(names,System.Array.Empty<Vector3>(),System.Array.Empty<Vector3>(),
                        System.Array.Empty<Color32>(),System.Array.Empty<BoneWeight>(),new List<int>());
                    maker.Masterwork(id,mesh,bind);
                    view.epochFabrics[i]=SewFabric(dye,mesh,id);
                    view.epochPortraits[i]=PortraitOfLegend(painting,id);
                    view.epochFinery[i]=SaveVanguardMesh(mesh);
                }
                if(id!="ratibor" && id!="asteria")continue;
                var extra=Garment(false);
                var actor=Object.Instantiate(view.avatars[i]);
                try
                {
                    actor.name=view.avatars[i].name;
                    SkirmishView.PinFinery(SkirmishView.FinerySource(actor),extra,dye);
                    var path=Generated+"/"+extra.name+".prefab";
                    var dressed=PrefabUtility.SaveAsPrefabAsset(actor,path);
                    if(dressed==null || dressed.GetComponentInChildren<Animation>(true)?.GetClipCount()!=8 ||
                        !System.Array.Exists(dressed.GetComponentsInChildren<SkinnedMeshRenderer>(true),
                            s=>s.sharedMesh==extra && s.sharedMaterial==dye && s.bones.Length==bind.Length &&
                               !System.Array.Exists(s.bones,b=>b==null)))
                        throw new BuildFailedException("Broken animated costume in "+path);
                    view.avatars[i]=dressed;
                }
                finally{ Object.DestroyImmediate(actor); }
            }
        }

        private sealed partial class Regalia
        {
            public void Sew(string id,Mesh mesh,Matrix4x4[] bind,bool portrait)
            {
                if(id=="asteria")Astronomer(portrait);
                else if(id=="ratibor")Falcon(portrait);
                else if(id=="granit")TideKeeper();
                else Attire(id);
                if(portrait)
                {
                    if(id=="granit" || id=="ratibor")Visor(id);
                    PortraitDetails(id);
                    if(id=="asteria")
                    {
                        On("head");
                        for(int s=-1;s<=1;s+=2)
                            Gaze(s,V(34*s,2006,71),.53f,false,azure,night);
                        Mouth(1935,90,25,2,C(0xa34b53),C(0xe38b86));
                    }
                }
                else Mantle(id);
                SaveSkin(mesh.name,mesh,bind,portrait?3800:1900);
            }

            private readonly Color azure=C(0x3371bf,.52f), frost=C(0x77edff,.94f),
                pearl=C(0xfaf5e1,.61f), garnet=C(0x96172e,.24f), flame=C(0xff7932,.91f);

            // Raised eight-point star. The cross and the four short rays
            // are separate bevels, fitted to the curvature of each setting.
            private void Star(Vector3 p,float w,float h,Color core,Color ray)
            {
                for(int i=0;i<8;i++)
                {
                    float a=i*Mathf.PI*.25f;
                    Vector3 u=V(Mathf.Sin(a),Mathf.Cos(a),0);
                    Vector3 end=V(u.x*w,u.y*h,0)*(i%2==0?1f:.63f);
                    Quill(p+u*(w*.12f),p+end*.47f+Z*3,p+end,V(u.y,-u.x,0),
                        w*.128f,w*.09f,brass,ray,sun);
                }
                Gem(p+Z*4,w*.29f,w*.36f,w*.25f,azure,core,ice);
            }

            private void Astronomer(bool close)
            {
                Color sapphire=C(0x242465,.31f), amethyst=C(0x6962d4,.58f);
                if(!close)
                {
                    // The crescent in Asteria's staff echoes the open diadem.
                    // Keep the face clear from lash to lash on the painted UVs.
                    On("head");
                    Gem(V(0,2053,85),11,23,9,azure,frost,ice);
                    for(int s=-1;s<=1;s+=2)
                    {
                        Quill(V(3*s,2049,82),V(43*s,2048,94),V(77*s,2099,93),Y,9,7,brass,gold,sun);
                        Quill(V(0,2040,80),V(40*s,2034,87),V(86*s,2088,97),Y,5,4,iron,silver,ice);
                        Gem(V(s*68,2070,105),9,15,7,sapphire,azure,frost);
                    }
                    On("chest");
                    Arc(V(0,1714,126),X,Y,32,5,132,276,brass,sun,16);
                    Star(V(0,1713,131),21,31,frost,pearl);
                    for(int s=-1;s<=1;s+=2)
                    {
                        Flute(V(s*26,1726,127),V(s*68,1736,121),V(s*119,1796,48),4,5,4,brass,sun,brass);
                        On(s<0?"upper_arm.L":"upper_arm.R");
                        for(int j=0;j<3;j++)
                            Quill(V(s*(192+17*j),1769-26*j,57),V(s*(270+19*j),1790-23*j,88),
                                V(s*(310+20*j),1887-47*j,35),Y,21-j*3,13,sapphire,amethyst,j==0?gold:silver);
                        On("chest");
                    }
                    On("staff");
                    for(int s=-1;s<=1;s+=2)
                    {
                        Quill(V(457,1688,30),V(472+s*96,1733,51),V(458+s*112,1819,55),
                            X,14,9,brass,gold,sun);
                        Gem(V(458+s*101,1798,53),12,25,11,azure,frost,ice);
                    }
                    return;
                }
                On("head");
                // Two fine strands follow the asymmetric fringe down the
                // temples. Small drops hang from the ear on the exposed side.
                for(int s=-1;s<=1;s+=2)
                {
                    for(int j=0;j<3;j++)
                        Quill(V(s*(12+12*j),2111+6*j,55),V(s*(93+j*7),2071,121),
                            V(s*(82+j*8),1970-17*j,69-j*6),X,5+j,4,sapphire,j==1?amethyst:C(0x443480),night);
                    for(int j=1;j<=4;j++)
                        Cab(V(s*(11+10*j),2042+j*j*.85f,78+4*j),3,3,3,brass,gold,pearl,5);
                }
                Arc(V(91,1924,6),X,Y,17,3,0,360,gold,pearl,14);
                Gem(V(91,1892,9),9,21,6,azure,frost,ice);
                On("chest");
                for(int s=-1;s<=1;s+=2)
                {
                    for(int i=0;i<3;i++)
                        Gem(V(s*(43+i*15),1731+i*10,120-i*15),5,7,4,azure,ice,pearl);
                    On(s<0?"forearm.L":"forearm.R");
                    Flute(V(s*350,1431,33),V(s*375,1370,52),V(s*405,1278,42),6,9,6,
                        brass,sun,gold);
                    Star(V(s*390,1321,51),20,41,frost,silver);
                    On("chest");
                }
                On("crystal");
                for(int i=0;i<4;i++)
                {
                    float a=i*Mathf.PI*.5f;
                    Gem(V(458+49*Mathf.Cos(a),1875+57*Mathf.Sin(a),55),7,15,5,azure,frost,ice);
                }
                On("braid_2");
                Plait(V(3,1705,-116),V(3,1536,-117),X,7,13,night,sapphire,amethyst,gold);
            }

            private void Falcon(bool close)
            {
                Color wine=C(0x631434), red=C(0xe12c3f), fire=C(0xff9a4f,.42f);
                if(!close)
                {
                    On("plume");
                    for(int i=-2;i<=2;i++)
                    {
                        Quill(V(i*12,2010,31-8*i*i),V(i*65,2243,91-35*i*i),
                            V(i*40,2270-11*i*i,-160+i*24),X,18,16,wine,i==0?gold:red,fire);
                    }
                    On("head");
                    // Three stepped ivory primaries sweep back along each
                    // temple. Separate plates leave the luminous eyes open.
                    for(int s=-1;s<=1;s+=2)
                    {
                        for(int i=0;i<3;i++)
                            Quill(V(s*96,1748+30*i,77),V(s*208,1767+34*i,84),
                                V(s*(199+17*i),1822+51*i,-24-18*i),Y,22,17,iron,pearl,gold);
                        Gem(V(s*155,1796,82),17,35,18,azure,frost,ice);
                    }
                    On("chest");
                    for(int s=-1;s<=1;s+=2)
                    {
                        // Folded silk fans out from the gorget.
                        Quill(V(7*s,1543,207),V(s*126,1528,204),V(s*229,1646,35),
                            Y,25,17,wine,red,fire);
                        Flute(V(s*3,1530,204),V(s*116,1512,228),V(s*181,1571,144),
                            7,9,5,brass,gold,sun);
                    }
                    Star(V(0,1550,214),30,44,frost,gold);
                    On("tabard");
                    for(int s=-1;s<=1;s+=2)
                    {
                        Silk(V(s*82,883,181),V(s*151,707,222),V(s*93,506,248),37,wine,red,gold);
                        Gem(V(106*s,597,243),14,33,12,brass,gold,sun);
                    }
                    return;
                }
                On("shield");
                for(int s=-1;s<=1;s+=2)
                {
                    // Rolled vanes curve away from the convex central boss.
                    for(int i=0;i<4;i++)
                        Quill(V(-591+s*68,1180-32*i,634-i*13),
                            V(-578+s*(159+i*12),1134-31*i,669-i*16),
                            V(-595+s*(244+i*15),1260-i*72,561-i*12+s*67),
                            Y,14,9,iron,i==0?pearl:silver,gold);
                    Arc(V(-591,1225,651),X,Y,64,6,s<0?89:269,182,gold,sun,16);
                    Gem(V(-591+s*64,1225,656),8,13,7,azure,frost,ice);
                }
                On("head");
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(17*s,1806,191),V(68*s,1814,179),V(117*s,1844,136),
                        Y,4,3,azure,frost,ice);
                    for(int i=0;i<3;i++)
                        Cab(V(s*(54+21*i),1695+17*i,155-8*i),6,7,5,brass,gold,sun,6);
                    Quill(V(14*s,1894,207),V(s*63,1892,165),V(s*134,1977,81),Y,8,7,iron,silver,ice);
                }
                On("chest");
                for(int s=-1;s<=1;s+=2)
                {
                    for(int i=0;i<4;i++)
                        Quill(V(s*42,1391-i*16,329-i*11),V(s*109,1370-i*11,287-i*8),
                            V(s*(172+i*20),1419-i*23,256-i*20),Y,11,7,brass,gold,sun);
                    for(int i=0;i<5;i++)
                        Gem(V(s*(32+24*i),1531+2*i*i,202-2*i*i),5,7,6,ash,brass,sun);
                }
                On("trail");
                for(int j=-2;j<=2;j++)
                    Quill(V(14*j,2208,-273),V(31*j+13,2245,-493),
                        V(41*j+98,1892+j*42,-631),X,17,15,wine,red,j==0?gold:fire);
            }

            private void TideKeeper()
            {
                Color ocean=C(0x066372,.46f), jade=C(0x2cd2b9,.65f);
                On("Head");
                for(int s=-1;s<=1;s+=2)
                {
                    // Inlaid tide lines follow the raised wall of the helm.
                    for(int j=0;j<3;j++)
                    {
                        Quill(V(17*s,1592+j*12,179-j*4),V(83*s,1602+j*21,167-j*11),
                            V(141*s,1657+j*27,95-j*8),Y,5,5,iron,j==1?gold:jade,ice);
                        Cab(V(s*(82+j*12),1465+j*18,150-j*5),7,8,7,ash,brass,sun,6);
                    }
                }
                On("Chest");
                for(int s=-1;s<=1;s+=2)
                {
                    for(int j=0;j<3;j++)
                        Quill(V(40*s,1257-j*23,269-j*10),V(135*s,1255-j*25,221-j*4),
                            V(240*s,1337-j*46,174-j*6),Y,10,11,ocean,jade,j==0?gold:ice);
                    for(int j=0;j<5;j++)
                        Cab(V(s*(69+j*23),1326+j*15,273-18*j),7,7,7,brass,gold,sun,6);
                    On(s<0?"Forearm.L":"Forearm.R");
                    Arc(V(416*s,1042,139),X,Y,64,6,0,360,brass,sun,20);
                    for(int i=0;i<8;i++)
                    {
                        float a=i*Mathf.PI*.25f;
                        Gem(V(416*s+64*Mathf.Sin(a),1042+64*Mathf.Cos(a),144),5,7,5,ocean,frost,ice);
                    }
                    On("Chest");
                }
                On("Hips");
                for(int s=-1;s<=1;s+=2)
                    Silk(V(s*84,863,177),V(s*164,693,234),V(s*127,550,261),46,
                        C(0x341e61),C(0x8c4ac4),gold);
                Star(V(0,758,242),49,65,frost,gold);
            }

            // One continuous strip over the existing jaw. The depth
            // follows the muzzle, with a soft Cupid's bow and a slim dark
            // seam. Both corners finish below the original skin.
            private void Mouth(float y,float z,float w,float lift,Color lip,Color light)
            {
                int lips=pos.Count;
                Color line=C(0x632431), border=C(0x9b5146);
                for(int i=0;i<=16;i++)
                {
                    float u=(i-8)*.125f;
                    float h=1f-u*u;
                    float x=w*u, seam=y+lift*u*u-.8f*h;
                    float front=z+2-(w*.82f)*u*u;
                    float dip=Mathf.Max(0f,1-4*Mathf.Abs(u));
                    float top=h*(7f-3f*dip)+1;
                    int first=Point(V(x,seam-9*h-1,front-6),border);
                    Point(V(x,seam-5*h-.7f,front+2*h),light);
                    Point(V(x,seam-.55f,front+1.6f*h),line);
                    Point(V(x,seam+.55f,front+1.6f*h),line);
                    Point(V(x,seam+.48f*top+.19f,front+1.8f*h),lip);
                    Point(V(x,seam+top,front-5),border);
                    if(i==0)continue;
                    for(int j=first;j<first+5;j++)
                    {
                        Face(j-6,j,j+1);
                        Face(j-6,j+1,j-5);
                    }
                }
                CutSmile(lips,w);
            }

            private void Attire(string id)
            {
                Color pine=C(0x117367), mint=C(0x71ebba,.48f), plum=C(0x55205a),
                    rose=C(0xdc3a62), amethyst=C(0xbe74fc,.57f), roseGold=C(0xffc087,.54f);
                // Face, garment and sleeve colours are intentionally linked.
                // Cuff centres are measured in each model's rest pose.
                (Color dark,Color cuff,Color edge,Color jewel,Vector3 centre)=id switch
                {
                    "veya"   => (pine,C(0x25a3ad),gold,frost,V(349,1009,231)),
                    "klin"   => (night,garnet,silver,flame,V(349,1009,231)),
                    "strizh" => (pine,mint,gold,frost,V(392,1148,163)),
                    "tikhon" => (iron,pine,gold,flame,V(378,1125,133)),
                    "gorn"   => (ash,brass,gold,flame,V(417,1100,202)),
                    "omela"  => (pine,C(0x8bb44a),mint,rose,V(352,1109,139)),
                    "lada"   => (ash,brass,cream,flame,V(374,1126,155)),
                    "mgla"   => (night,plum,amethyst,rose,V(384,1131,114)),
                    "iskra"  => (iron,azure,ice,frost,V(337,1106,122)),
                    _=>throw new BuildFailedException("Missing costume "+id)
                };
                On("Head");
                switch(id)
                {
                    case "iskra": Mouth(1519,117,31,3,C(0xb84d54),C(0xf58d88)); break;
                    case "omela": Mouth(1521,119,29,1,C(0xb33158),C(0xff8093)); break;
                    case "strizh": Mouth(1540,109,32,5,C(0x9b443c),C(0xdb7961)); break;
                    case "lada": Mouth(1540,111,28,-1,C(0xac4838),C(0xed8062)); break;
                }
                for(int s=-1;s<=1;s+=2)
                {
                    On("Head");
                    switch(id)
                    {
                        case "veya":
                            // Split strands and tiny ear cuff below the knot.
                            for(int i=0;i<4;i++)
                                Quill(V(s*(27+27*i),1792,124-i*13),V(s*(74+23*i),1852,168-i*26),
                                    V(s*(24+13*i),1919,6-i*13),X,8,7,ash,brass,roseGold);
                            Arc(V(s*139,1668,24),X,Y,19,4,0,360,gold,sun,14);
                            for(int i=0;i<4;i++)
                                Cab(V(s*(66+i*7),1675+3*(i%2),129-i*5),2,2,2,ash,brass,roseGold,5);
                            break;
                        case "klin":
                            // Cross-stitched mask and silver picking at the temples.
                            for(int i=0;i<5;i++)
                                Quill(V(s*(18+i*19),1648+i*5,159-10*i),
                                    V(s*(28+i*19),1643+i*5,180-10*i),
                                    V(s*(34+i*19),1650+i*5,151-10*i),Y,4,4,iron,silver,ice);
                            for(int i=0;i<3;i++)
                                Quill(V(s*(45+24*i),1788,107-14*i),V(s*(57+25*i),1918,112-24*i),
                                    V(s*(23+46*i),1997-33*i,-30),X,9,8,night,iron,silver);
                            break;
                        case "gorn":
                        case "tikhon":
                            bool smith=id=="gorn";
                            for(int i=0;i<5;i++)
                                Quill(smith?V(s*(16+i*10),1538,148-i*5):V(s*(16+i*10),1522,137-i*6),
                                    smith?V(s*(112-5*i),1471-i*8,221-i*7):V(s*(103-6*i),1385-i*12,266-i*9),
                                    smith?V(s*(28+14*i),1318+i*11,224-i*10):V(s*(18+13*i),1196+i*30,305-i*15),
                                    X,9,9,smith?ash:iron,smith?brass:silver,smith?roseGold:ice);
                            break;
                        case "mgla":
                            for(int i=0;i<4;i++)
                                Quill(V(s*(4+i*12),1563-i*9,155-i*4),V(s*(62+i*6),1548-i*8,164-8*i),
                                    V(s*(101+i*6),1588-i*21,83-5*i),Y,6,5,night,plum,amethyst);
                            Gem(V(s*31,1651,107),6,17,6,plum,rose,ice);
                            break;
                        case "lada":
                            for(int i=0;i<4;i++)
                                Quill(V(s*(49+12*i),1682,84-i*7),V(s*(76+13*i),1634,113-i*12),
                                    V(s*(78+7*i),1575-i*37,75-i*6),X,8,5,ash,brass,cream);
                            for(int i=0;i<6;i++)
                                Cab(V(s*(31+5*i),1586+4*(i%3),97-i*2),2,2,2,ash,ash,brass,5);
                            break;
                        case "omela":
                            for(int i=0;i<5;i++)
                            {
                                Quill(V(s*(81+i*8),1654-i*11,71-i*12),V(s*(139+i*10),1506,189-i*18),
                                    V(s*(107+i*11),1426-i*24,180-i*16),X,12,6,plum,rose,roseGold);
                                Gem(V(s*(84+i*11),1598-24*i,99+9*i),5,11,4,pine,mint,cream);
                            }
                            break;
                        case "iskra":
                            for(int i=0;i<5;i++)
                                Quill(V(s*(50+13*i),1698,104-i*14),V(s*(153+4*i),1560,111-6*i),
                                    V(s*(109+12*i),1411-i*13,145-9*i),X,8,7,iron,silver,pearl);
                            Quill(V(s*38,1585,99),V(s*59,1581,100),V(s*78,1570,69),Y,3,3,azure,frost,ice);
                            break;
                        case "strizh":
                            for(int i=0;i<4;i++)
                                Quill(V(s*(99+i*6),1557-i*17,61),V(s*(170+i*10),1531-i*18,123),
                                    V(s*(204-i*22),1573-i*41,38),Y,11,6,pine,mint,cream);
                            break;
                    }
                    On(s<0?"Fore.L":"Fore.R");
                    var cuffAt=V(centre.x*s,centre.y,centre.z);
                    for(int i=0;i<3;i++)
                    {
                        var origin=cuffAt+V(s*(i-1)*31,-14,-13*(i-1)*(i-1));
                        Quill(origin-Y*29,origin+V(s*16,27,41),origin+V(s*(33-17*i),88-i*16,-12),
                            X,21,14,dark,cuff,edge);
                    }
                    Gem(cuffAt+Z*19,14,23,11,dark,jewel,pearl);
                    On("Chest");
                    Embroidery(id,s,dark,cuff,edge,jewel);
                }
            }

            private void Embroidery(string id,int s,Color shade,Color fabric,Color edge,Color jewel)
            {
                if(id=="gorn" || id=="tikhon")
                {
                    bool smith=id=="gorn";
                    // Braided, two-tone edging of the heavy apron and stole.
                    var a=smith?V(s*121,1318,181):V(s*141,1245,174);
                    var b=smith?V(s*156,1095,222):V(s*180,821,281);
                    var c=smith?V(s*175,1013,209):V(s*217,388,275);
                    Flute(a,b,c,10,12,7,shade,fabric,edge,7);
                    for(int i=0;i<7;i++)
                    {
                        float t=(i+1)*.12f;
                        var p=Bezier(a,b,c,t);
                        Quill(p+V(-15,8,6),p+Z*21,p+V(16,-9,6),Y,6,4,shade,edge,sun);
                        Gem(p+Y*14+Z*12,5,10,6,shade,jewel,sun);
                    }
                    return;
                }
                if(id=="lada" || id=="omela")
                {
                    bool pelt=id=="lada";
                    // Layered fur on Lada, paired leaves on Omela.
                    for(int i=0;i<6;i++)
                    {
                        var root=pelt?V(s*(108+i*17),1399-12*i,145-i*11):V(s*(81-i*5),1265-i*48,169);
                        var tip=pelt?V(s*(148+i*18),1253-i*22,116-i*11):V(s*(155-i*8),1306-i*55,116+i*15);
                        Quill(root,(root+tip)*.5f+Z*76,tip,pelt?X:Y,22,17,shade,fabric,edge);
                        Quill(root,(root+tip)*.5f+Z*106,tip,pelt?X:Y,5,5,shade,edge,pearl);
                        Gem(root+Z*20,6,10,7,shade,jewel,cream);
                    }
                    return;
                }
                bool high=id=="veya" || id=="klin";
                var pin=id=="iskra"?V(s*113,1226,174):
                    id=="strizh"?V(s*111,1183,181):id=="mgla"?V(s*117,1208,142):
                    V(s*135,1366,199);
                if(id=="iskra")
                {
                    Arc(pin,X,Y,35,4,0,360,edge,gold,16);
                    Star(pin+Z*7,30,44,jewel,edge);
                }
                else
                {
                    // One side of a sunburst, a falcon feather or a serrated rib.
                    int dir=id=="klin" || id=="mgla"?-1:1;
                    for(int i=0;i<4;i++)
                    {
                        var p=pin+V(-s*(60-13*i),-26*i,13-10*i);
                        var end=pin+V(s*(84-i*5),dir*(49-i*8)-i*25,-88+13*i);
                        Quill(p,(p+end)*.5f+Z*45,end,Y,10,7,shade,fabric,edge);
                    }
                    Gem(pin+Z*15,12,27,11,shade,jewel,pearl);
                }
                if(high)
                {
                    for(int i=0;i<4;i++)
                    {
                        var p=V(s*(54+15*i),1190-i*17,124-4*i);
                        Quill(p+V(-22,16,-7),p+Z*29,p+V(23,-17,-8),Y,6,5,shade,edge,pearl);
                    }
                }
            }
        }
    }
}
