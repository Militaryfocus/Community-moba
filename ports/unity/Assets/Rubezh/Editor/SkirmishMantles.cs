using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private sealed partial class Regalia
        {
            // Major breaks in the outline must survive a battle camera.
            // These are solid, double-sided by construction, with separate
            // silhouette, face and bevel colours. Every vane shares the
            // existing weight of the moving piece it sprouts from.
            private void Mantle(string id)
            {
                for(int s=-1;s<=1;s+=2)
                {
                    Vector3 P(float x,float y,float z) => V(s*x,y,z);
                    switch(id)
                    {
                        case "asteria":
                            On(s<0?"cape_L_2":"cape_R_2");
                            for(int j=0;j<4;j++)
                            {
                                Quill(P(206,1085-j*34,-131),P(368+j*43,885,-155-j*51),
                                    P(400+j*51,372+j*105,-390+j*32),X,
                                    68-j*9,21,C(0x1b1653),C(0x4d38b6),j==0?gold:azure);
                                Quill(P(264,973-j*32,-103),P(361+j*42,802,-132-j*50),
                                    P(403+j*51,377+j*105,-382+j*32),X,8,6,azure,silver,frost);
                            }
                            break;
                        case "ratibor":
                            On(s<0?"pauldron.L":"pauldron.R");
                            for(int j=0;j<5;j++)
                            {
                                Quill(P(371,1525-j*33,42),P(625,1560-j*9,-59),
                                    P(668+j*32,1848-j*89,-235-j*32),Y,
                                    66-j*4,32,iron,j<3?pearl:garnet,j<3?gold:flame);
                                Quill(P(401,1545-j*29,68),P(615,1567-j*12,-21),
                                    P(665+j*32,1848-j*89,-227-j*32),Y,9,10,brass,gold,sun);
                            }
                            break;
                        case "gorn":
                            Shoulder(s);
                            // A vented, cast-iron shoulder. Ember inside.
                            for(int j=0;j<3;j++)
                                Quill(P(282,1401-j*41,63),P(518,1586-j*24,69-j*45),
                                    P(556+j*29,1599-j*66,-186-j*39),Y,
                                    61-j*8,32,ash,j==1?flame:brass,j==1?gold:iron);
                            break;
                        case "tikhon":
                            On("CapeHem");
                            Quill(P(149,929,-178),P(411,629,-151),P(324,186,-452),X,84,38,iron,C(0x106d7c),gold);
                            Quill(P(165,885,-192),P(452,655,-162),P(502,440,-333),X,45,22,brass,gold,sun);
                            break;
                        case "strizh":
                            On("CapeHem");
                            // Primary feathers overlap like a folded wing.
                            for(int j=0;j<5;j++)
                            {
                                Quill(P(121+j*21,1077-j*32,-329),P(356,771+j*24,-568),
                                    P(339+j*63,313+j*84,-746+j*48),X,
                                    67-j*6,28,C(0x054455),C(j%2==0?0x148687:0x42c7a6),j==4?gold:ice);
                            }
                            break;
                        case "mgla":
                            On("CapeHem");
                            for(int j=0;j<5;j++)
                            {
                                Quill(P(102+j*28,951,-234),P(472+j*51,418+j*62,-275),
                                    P(290+j*90,127+j*82,-661+j*24),X,
                                    84-j*6,37,night,j%2==0?C(0x502063):C(0x713795),C(0xaf54ed,.41f));
                                Quill(P(135+j*25,921,-206),P(475+j*50,439+j*60,-238),
                                    P(292+j*90,132+j*82,-647+j*24),X,10,8,night,C(0xc75cf5),garnet);
                            }
                            break;
                        case "iskra":
                            On("MantleHem");
                            for(int j=0;j<3;j++)
                            {
                                Quill(P(180+j*38,808,-303),P(438+j*65,557,-392),
                                    P(313+j*173,164+j*142,-661+j*30),X,92-j*17,29,iron,azure,ice);
                                Quill(P(232+j*39,761,-272),P(472+j*65,563,-353),
                                    P(318+j*173,168+j*142,-655+j*30),X,13,11,azure,frost,ice);
                            }
                            break;
                        case "omela":
                            On("MantleHem");
                            for(int j=0;j<4;j++)
                            {
                                Quill(P(96+j*36,944,-230),P(478+j*45,668,-408),
                                    P(278+j*123,213+j*59,-616+j*51),X,103-j*13,
                                    31,C(0x14523e),C(j%2==0?0x5ca932:0x3e8039),C(0xbde562));
                                Quill(P(143+j*34,907,-209),P(481+j*45,649,-365),
                                    P(281+j*123,217+j*59,-609+j*51),X,12,10,C(0x588338),gold,cream);
                            }
                            break;
                        case "lada":
                            // The pelt is carried on one side of the rig.
                            if(s>0)break;
                            On("CapeHem");
                            for(int j=0;j<6;j++)
                                Quill(P(126+j*18,892,-238),P(428+j*52,775,-364),
                                    P(346+j*53,357+j*61,-581+j*21),X,79-j*7,42,
                                    C(0x7d4230),j%2==0?brass:C(0xe39252),cream);
                            break;
                        case "veya":
                            On("Hem");
                            Quill(P(204,998,-236),P(515,727,-264),
                                P(494,277,-548),X,103,37,C(0x124763),C(0x1aa3a7),gold);
                            break;
                        case "klin":
                            On("Hem");
                            for(int j=0;j<4;j++)
                                Quill(P(169+j*23,990,-237),P(352+j*43,624,-364),
                                    P(334+j*88,173+j*114,-511+j*22),X,71-j*8,35,night,
                                    j%2==0?garnet:iron,j==3?silver:C(0xf23748));
                            break;
                    }
                }
            }

            // Build knuckles around the rig-specific grip. There are no
            // floating finger bones, live cloth simulations or new skins.
            private void PortraitDetails(string id)
            {
                if(id=="granit")return; // plates are part of the LOD forge
                if(id=="asteria")
                {
                    for(int i=1;i<=4;i++)
                    {
                        On("finger"+i+".L");
                        Gem(V(-410-13*i,1184,39),6,7,5,brass,gold,i==2?frost:pearl);
                    }
                    On("chest");
                    for(int s=-1;s<=1;s+=2)
                    {
                        Plait(V(19*s,1740,133),V(103*s,1601,85),X*s,5,7,
                            C(0x242465),azure,silver,gold);
                        Gem(V(100*s,1605,93),11,23,11,azure,frost,ice);
                    }
                    return;
                }
                (Vector3 a,Vector3 b,Color hide,Color steel,Color trim)=id switch
                {
                    "ratibor"=>(V(-527,1095,374),V(609,1049,317),iron,pearl,gold),
                    "tikhon"=>(V(-382,1096,256),V(382,1131,200),iron,brass,gold),
                    "gorn"=>(V(-439,1096,302),V(439,1096,302),ash,iron,brass),
                    "iskra"=>(V(-400,1142,253),V(391,1135,251),C(0x25297c),azure,ice),
                    "omela"=>(V(-399,1151,242),V(390,1084,243),C(0x4c2638),C(0x398966),gold),
                    "strizh"=>(V(-387,1094,280),V(387,1129,223),C(0x193236),C(0x0b7269),gold),
                    "lada"=>(V(-387,1092,268),V(387,1127,211),ash,brass,cream),
                    "mgla"=>(V(-377,1090,275),V(377,1125,218),night,C(0x6a2c90),C(0xd67aff,.59f)),
                    "veya"=>(V(-344,1004,279),V(344,1004,279),iron,C(0x157c7d),gold),
                    _=>(V(-344,1004,279),V(344,1004,279),night,garnet,silver)
                };
                for(int s=-1;s<=1;s+=2)
                {
                    bool falcon=id=="ratibor";
                    On((falcon?"hand":"Hand")+(s<0?".L":".R"));
                    Vector3 hand=s<0?a:b;
                    float size=falcon?1.32f:id=="gorn"?1.13f:1f;
                    for(int j=0;j<4;j++)
                    {
                        var k=hand+V(s*(31-j*2),28-j*19,3-j*j)*size;
                        Quill(k+V(12*s,4,-35)*size,k+V(14*s,4,36)*size,
                            k+V(-27*s,0,27)*size,Y,12*size,16*size,hide,steel,trim);
                        Gem(k+V(2*s,2,18)*size,7*size,7*size,6*size,hide,trim,steel);
                    }
                    Quill(hand+V(-27*s,35,-22)*size,hand+V(-55*s,24,17)*size,
                        hand+V(-21*s,-4,40)*size,Y,18*size,16*size,hide,steel,trim);
                    // Raised scallops and inlaid lines keep the large plates
                    // legible as overlapping pieces when lit from the side.
                    if(falcon)On(s<0?"pauldron.L":"pauldron.R");
                    else Shoulder(s);
                    var q=falcon?V(s*430,1539,191):V(s*282,id=="klin" || id=="veya"?1471:1360,112);
                    float r=falcon?1.68f:1f;
                    for(int j=0;j<4;j++)
                    {
                        Vector3 d=q-Y*(j*28*r);
                        Quill(d+V(-67*s,9,-59)*r,d+V(67*s,11,107-j*11)*r,
                            d+V((166-j*7)*s,82-j*9,-46)*r,Y,(25-j)*r,15*r,hide,steel,trim);
                        Quill(d+V(-48*s,9,-21)*r,d+V(70*s,5,135-j*11)*r,
                            d+V((165-j*7)*s,79-j*9,-32)*r,Y,4*r,5*r,steel,trim,pearl);
                        Gem(d+V(55*s,20,50-j*6)*r,7*r,10*r,7*r,hide,trim,pearl);
                    }
                }
            }
        }
    }
}
