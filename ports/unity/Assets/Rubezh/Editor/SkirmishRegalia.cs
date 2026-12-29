using System.Collections.Generic;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Directional contact shadows in bind space. Paint the gaps between
        // plates, beneath a visor, etc. once at import. Nothing to bind, read
        // back or update on the phone. Alpha remains the material selector.
        private static void PaintDepth(Vector3[] p,Vector3[] normals,Color32[] dye,int[] faces)
        {
            Vector3 lo=p[0],hi=p[0];
            foreach(var v in p)
            {
                lo.x=Mathf.Min(lo.x,v.x); lo.y=Mathf.Min(lo.y,v.y); lo.z=Mathf.Min(lo.z,v.z);
                hi.x=Mathf.Max(hi.x,v.x); hi.y=Mathf.Max(hi.y,v.y); hi.z=Mathf.Max(hi.z,v.z);
            }
            // Limit each grid axis even on an oversized source mesh. The
            // empty border guarantees that all eleven ray steps are in bounds.
            const int pad=12;
            var size=hi-lo;
            float scale=168f/Mathf.Max(2f,Mathf.Max(size.x,Mathf.Max(size.y,size.z)));
            int w=(int)(size.x*scale)+2*pad+1,h=(int)(size.y*scale)+2*pad+1;
            int plane=w*h;
            var solid=new byte[plane*((int)(size.z*scale)+2*pad+1)];
            var grid=new Vector3[p.Length];
            for(int i=0;i<p.Length;i++)grid[i]=(p[i]-lo)*scale+new Vector3(pad,pad,pad);
            for(int f=0;f<faces.Length;f+=3)
            {
                var a=grid[faces[f]];
                var u=grid[faces[f+1]]-a;
                var v=grid[faces[f+2]]-a;
                int steps=1+(int)(1.35f*Mathf.Max(u.magnitude,Mathf.Max(v.magnitude,(v-u).magnitude)));
                u*=1f/steps; v*=1f/steps;
                for(int j=0;j<=steps;j++)
                {
                    var q=a+u*j;
                    for(int k=j;k<=steps;k++,q+=v)
                        solid[(int)q.x+w*(int)q.y+plane*(int)q.z]=1;
                }
            }

            var dirs=new Vector3[26];
            var offsets=new int[26];
            int d=0;
            for(int z=-1;z<=1;z++)
            for(int y=-1;y<=1;y++)
            for(int x=-1;x<=1;x++)
            {
                if(x==0 && y==0 && z==0)continue;
                dirs[d]=new Vector3(x,y,z).normalized;
                offsets[d++]=x+w*y+plane*z;
            }
            for(int i=0;i<p.Length;i++)
            {
                var q=grid[i]; var n=normals[i]; var c=dye[i];
                if(c.a>=233)continue;
                int origin=(int)q.x+w*(int)q.y+plane*(int)q.z;
                float cover=0f,total=.001f;
                for(int j=0;j<dirs.Length;j++)
                {
                    var ray=dirs[j];
                    float weight=n.x*ray.x+n.y*ray.y+n.z*ray.z-.14f;
                    if(weight<=0f) continue;
                    total+=weight;
                    // Skip the surface cell and its immediate neighbours.
                    for(int s=2;s<=11;s++)
                    {
                        if(solid[origin+s*offsets[j]]==0)continue;
                        cover+=weight*(1f-.072f*(s-2));
                        break;
                    }
                }
                float shadow=cover/total;
                dye[i]=new Color32((byte)(c.r*(1f-.49f*shadow)+.5f),
                    (byte)(c.g*(1f-.42f*shadow)+.5f),(byte)(c.b*(1f-.29f*shadow)+.5f),c.a);
            }
        }

        // Jewellery, tailored cloth and weapons are fitted in each hero's
        // bind space, in millimetres. They join the existing skin in place,
        // never becoming separate renderers, transforms or physics objects.
        private sealed partial class Regalia
        {
            private readonly string[] joints;
            private readonly List<Vector3> pos;
            private readonly List<Vector3> normal;
            private readonly List<Color32> dye;
            private readonly List<BoneWeight> rig;
            private readonly List<int> faces;
            private readonly int first, firstFace;
            private int bone;

            public Regalia(string[] joints,Vector3[] p,Vector3[] n,Color32[] c,BoneWeight[] weights,List<int> indices)
            {
                this.joints=joints;
                // Some imported flower tips and cape seams contain collapsed
                // triangles. Only prune rigid faces sharing one joint. A fold
                // attached to multiple bones could still unfold in motion.
                var used=new int[p.Length];
                int write=0;
                for(int f=0;f<indices.Count;f+=3)
                {
                    int a=indices[f],b=indices[f+1],k=indices[f+2];
                    if(weights[a].weight0==1f && weights[b].weight0==1f && weights[k].weight0==1f &&
                        weights[a].boneIndex0==weights[b].boneIndex0 &&
                        weights[a].boneIndex0==weights[k].boneIndex0 &&
                        Vector3.Cross(p[b]-p[a],p[k]-p[a]).sqrMagnitude<1e-18f)continue;
                    indices[write++]=a; indices[write++]=b; indices[write++]=k;
                    used[a]=used[b]=used[k]=1;
                }
                indices.RemoveRange(write,indices.Count-write);
                pos=new List<Vector3>(p.Length+3000);
                normal=new List<Vector3>(pos.Capacity);
                dye=new List<Color32>(pos.Capacity);
                rig=new List<BoneWeight>(pos.Capacity);
                for(int i=0;i<used.Length;i++)
                {
                    if(used[i]==0)continue;
                    used[i]=pos.Count;
                    pos.Add(p[i]); normal.Add(n[i]); dye.Add(c[i]); rig.Add(weights[i]);
                }
                for(int i=0;i<indices.Count;i++)indices[i]=used[indices[i]];
                first=pos.Count;
                faces=indices;
                firstFace=faces.Count;
            }

            public void Fit(string id,Mesh mesh,Matrix4x4[] bind)
            {
                switch(id)
                {
                    case "veya": Duelist(true); break;
                    case "klin": Duelist(false); break;
                    case "gorn": Crucible(); break;
                    case "tikhon": SunBell(); break;
                    case "strizh": Windfeather(); break;
                    case "mgla": NightVeil(); break;
                    case "iskra": Tempest(); break;
                    case "omela": Blackthorn(); break;
                    case "lada": WinterHunt(); break;
                    default: throw new BuildFailedException("Missing regalia for "+id);
                }
                Mantle(id);
                Boots(id);
                Contour(id);
                SaveSkin(id,mesh,bind,4600);
            }

            // Anatomical leg sections with smooth, fixed ends at the hip,
            // knee and ankle. Imported boot clips, stance and joint lengths
            // stay unchanged. Transport the normal by the inverse transpose
            // of each section rather than smoothing away hard armour edges.
            private void Contour(string id)
            {
                bool duelist=id=="veya" || id=="klin";
                (float knee,float width,float depth,float muscle)=id switch
                {
                    "gorn"   =>(.51f,.179f,.031f,.21f),
                    "tikhon" =>(.49f,.162f,-.04f,.16f),
                    "omela"  =>(.55f,.13f,-.04f,.12f),
                    "iskra"  =>(.55f,.132f,-.04f,.12f),
                    "lada"   =>(.51f,.177f,-.02f,.22f),
                    "strizh" =>(.51f,.174f,-.023f,.17f),
                    "mgla"   =>(.51f,.169f,-.025f,.14f),
                    _        =>(.574f,.153f,0f,.19f)
                };
                for(int i=0;i<pos.Count;i++)
                {
                    string name=joints[rig[i].boneIndex0];
                    var p=pos[i]; var n=normal[i];
                    bool thigh=name=="Thigh.L" || name=="Thigh.R";
                    if(thigh || name=="Shin.L" || name=="Shin.R")
                    {
                        float a=thigh?knee+.022f:.143f;
                        float b=thigh?(duelist?.95f:.85f):knee-.022f;
                        float t=(p.y-a)/(b-a);
                        if(t>0f && t<1f)
                        {
                            float side=p.x<0f?-1:1;
                            float dx=p.x-side*(thigh?.143f:width),dz=p.z-(thigh?0f:depth);
                            float h=t*(1f-t);
                            float bell=16f*h*h;
                            float slope=32f*h*(1f-2f*t);
                            float bias=thigh?.68f:1.75f*t;
                            float bulge=muscle*bell*bias;
                            float derivative=muscle*(slope*bias+bell*(thigh?0:1.75f))/(b-a);
                            float fore=thigh?.035f:-.036f;
                            p.x+=bulge*dx;
                            p.z+=bulge*(dz*.86f+fore);
                            n.x/=1f+bulge;
                            n.z/=1f+.86f*bulge;
                            n.y-=derivative*(n.x*dx+n.z*(dz*.86f+fore));
                            pos[i]=p; normal[i]=n.normalized;
                        }
                    }
                    // Warm reflected light along raised edges and a cooler
                    // hem. Preserve the material byte and luminous inlays.
                    var c=dye[i];
                    if(c.a>191)continue;
                    float low=Mathf.Clamp01((.89f-p.y)*1.25f);
                    float raised=Mathf.Clamp01(n.y*.78f+n.z*.33f+.08f);
                    float wear=c.a>85?raised*raised:.11f*raised;
                    float high=Mathf.Clamp01((p.y-.45f)*1.2f);
                    float shade=.96f+.092f*high-.14f*low;
                    dye[i]=new Color32((byte)Mathf.Min(255,c.r*shade+16*wear),
                        (byte)Mathf.Min(255,c.g*(shade+.035f*low)+13*wear),
                        (byte)Mathf.Min(255,c.b*(shade+.098f*low)+9*wear),c.a);
                }
            }

            private void SaveSkin(string id,Mesh mesh,Matrix4x4[] bind,int budget)
            {
                int extra=(faces.Count-firstFace)/3;
                if(extra==0 || extra>budget || pos.Count>65535)
                    throw new BuildFailedException("Regalia budget exceeded "+id+" "+extra);
                // Only accumulate normals on the new faces. Original glTF
                // hard edges, face normals and weights remain untouched.
                for(int i=first;i<normal.Count;i++)
                {
                    var n=normal[i].normalized;
                    if(!(n.x*n.x+n.y*n.y+n.z*n.z>.99f))
                        throw new BuildFailedException("Invalid regalia normal on "+id+" vertex "+i);
                    normal[i]=n;
                }
                mesh.SetVertices(pos);
                var ns=normal.ToArray();
                var colours=dye.ToArray();
                PaintDepth(pos.ToArray(),ns,colours,faces.ToArray());
                mesh.normals=ns;
                mesh.colors32=colours;
                mesh.bindposes=bind; mesh.boneWeights=rig.ToArray();
                mesh.SetTriangles(faces,0);
                SetExpression(mesh);
                mesh.RecalculateBounds();
                Debug.Log($"REGALIA_OK {id} addedTriangles={extra} vertices={pos.Count} joints={joints.Length}");
            }

            private readonly Color night=C(0x17142e), iron=C(0x314268,.56f), silver=C(0x9fbede,.61f),
                ice=C(0xe4f7ff,.63f), ash=C(0x71333b,.52f), brass=C(0xca7332,.59f),
                gold=C(0xf4b94f,.65f), sun=C(0xffedac,.68f), cream=C(0xffedca);
            private static readonly Vector3 X=V(1,0,0),Y=V(0,1,0),Z=V(0,0,1);
            private static Color C(int rgb,float grade=.09f) =>
                new Color((rgb>>16)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,grade);
            private static Vector3 V(float x,float y,float z) => new Vector3(x,y,z);
            private static Vector3 Bezier(Vector3 a,Vector3 b,Vector3 c,float t) =>
                Vector3.Lerp(Vector3.Lerp(a,b,t),Vector3.Lerp(b,c,t),t);

            private void On(string name)
            {
                bone=System.Array.IndexOf(joints,name);
                if(bone<0)throw new BuildFailedException("Regalia joint missing "+name);
            }
            private void Shoulder(int s) => On(s<0?"Upper.L":"Upper.R");
            private int Point(Vector3 p,Color paint)
            {
                int i=pos.Count;
                pos.Add(p*.001f); dye.Add(paint); normal.Add(Vector3.zero);
                rig.Add(new BoneWeight{boneIndex0=bone,weight0=1f});
                return i;
            }
            private void Face(int a,int b,int c)
            {
                // Work in millimetres here so that Unity's normalization
                // threshold never drops a narrow bevel at a feather tip.
                var n=Vector3.Cross((pos[b]-pos[a])*1000f,(pos[c]-pos[a])*1000f).normalized;
                normal[a]+=n;normal[b]+=n;normal[c]+=n;
                faces.Add(a);faces.Add(b);faces.Add(c);
            }
            private void Join(int start,int count)
            {
                for(int i=0;i<count;i++)
                {
                    int a=start+i,b=start+(i+1)%count;
                    Face(a,b,b+count);Face(a,b+count,a+count);
                }
            }
            private void Cap(int start,int count,bool reverse)
            {
                for(int i=1;i<count-1;i++)
                    if(reverse)Face(start,start+i+1,start+i);
                    else Face(start,start+i,start+i+1);
            }

            // A bowed ridge with a pair of burnished cutting edges. 'wide'
            // selects the broad face, 'bow' controls both sweep and camber.
            private void Quill(Vector3 a,Vector3 bow,Vector3 tip,Vector3 wide,float width,float depth,
                Color root,Color blade,Color edge)
            {
                var ax=(tip-a).normalized;
                var v=Vector3.Cross(ax,wide).normalized;
                var u=Vector3.Cross(v,ax).normalized;
                int start=pos.Count;
                for(int i=0;i<4;i++)
                {
                    float t=i==0?0:i==1?.34f:i==2?.69f:.925f;
                    var m=Bezier(a,bow,tip,t);
                    float w=width*(i==0?.48f:i==1?1f:i==2?.71f:.24f);
                    float h=depth*(i==0?.69f:i==1?1f:i==2?.72f:.29f);
                    var bevel=i==0?root:edge;
                    var face=i==0?root:i==3?Color.Lerp(blade,edge,.57f):blade;
                    Point(m+u*w,bevel);
                    Point(m+v*h,face);
                    Point(m-u*w,bevel);
                    Point(m-v*h,face);
                    if(i>0)Join(start+(i-1)*4,4);
                }
                Cap(start,4,true);
                int top=Point(tip,edge);
                for(int j=0;j<4;j++)Face(start+12+j,start+12+(j+1)%4,top);
            }

            // Cross-sectioned chased metal, brocade and strands of hair.
            private void Flute(Vector3 a,Vector3 b,Vector3 c,float ra,float rb,float rc,
                Color root,Color middle,Color end,int slices=5)
            {
                var axis=(c-a).normalized;
                var refAxis=Mathf.Abs(axis.z)>.84f?X:Z;
                var u=Vector3.Cross(refAxis,axis).normalized;
                var v=Vector3.Cross(axis,u);
                int start=pos.Count;
                for(int i=0;i<=4;i++)
                {
                    float t=i*.25f;
                    var m=Bezier(a,b,c,t);
                    float r=i<2?Mathf.Lerp(ra,rb,t*2):Mathf.Lerp(rb,rc,t*2-1);
                    var col=i<2?Color.Lerp(root,middle,t*2):Color.Lerp(middle,end,t*2-1);
                    for(int j=0;j<slices;j++)
                    {
                        float f=(j+.25f)*Mathf.PI*2/slices;
                        Point(m+r*(Mathf.Cos(f)*u+Mathf.Sin(f)*v),col);
                    }
                    if(i>0)Join(start+(i-1)*slices,slices);
                }
                Cap(start,slices,true);Cap(start+4*slices,slices,false);
            }

            // Faceted stone or rounded plate. The raised girdle is offset
            // towards the light; a thin lower lip carries the shadow colour.
            private void Cab(Vector3 at,float w,float h,float d,Color low,Color mid,Color top,int n=8)
            {
                int start=pos.Count;
                for(int k=0;k<4;k++)
                {
                    float t=k==0?-.92f:k==1?-.36f:k==2?.35f:.88f;
                    float r=k==0?.47f:k==1?1f:k==2?.89f:.4f;
                    for(int i=0;i<n;i++)
                    {
                        float a=i*2*Mathf.PI/n;
                        var col=k==0?low:k==1?Color.Lerp(low,mid,.65f):k==2?mid:top;
                        Point(at+V(Mathf.Sin(a)*w*r,t*h,Mathf.Cos(a)*d*r),col);
                    }
                    if(k>0)Join(start+(k-1)*n,n);
                }
                Cap(start,n,true);Cap(start+3*n,n,false);
            }
            private void Gem(Vector3 p,float w,float h,float d,Color low,Color fire,Color hot)
            {
                int bottom=Point(p-Y*h,low);
                Point(p+Z*d,hot);Point(p+X*w,fire);Point(p-Z*d,fire);Point(p-X*w,fire);
                int top=Point(p+Y*h,hot);
                for(int i=0;i<4;i++)
                {
                    int a=bottom+1+i,b=bottom+1+(i+1)%4;
                    Face(bottom,b,a);Face(top,a,b);
                }
            }

            private void Arc(Vector3 center,Vector3 u,Vector3 v,float radius,float tube,
                float from,float turn,Color outer,Color inner,int n)
            {
                var normal=Vector3.Cross(u,v).normalized;
                int start=pos.Count;
                for(int i=0;i<=n;i++)
                {
                    float t=i/(float)n;
                    float f=(from+turn*t)*Mathf.PI/180;
                    var r=u*Mathf.Cos(f)+v*Mathf.Sin(f);
                    var p=center+r*radius;
                    float w=tube*(turn==360?1:Mathf.Min(1f,Mathf.Min(t,1-t)*6+.11f));
                    Point(p+r*w,outer);
                    Point(p-normal*w,inner);
                    Point(p-r*w,outer);
                    Point(p+normal*w,inner);
                    if(i>0)Join(start+(i-1)*4,4);
                }
                if(turn!=360){Cap(start,4,true);Cap(start+n*4,4,false);}
            }

            // Pleated, gold-edged panels with two tapers and a cut tip.
            // Each panel stays on the original coat or skirt joint.
            private void Silk(Vector3 top,Vector3 fold,Vector3 end,float half,Color shade,Color fabric,Color edge)
            {
                for(int j=0;j<6;j++)
                {
                    float t=j==0?0:j==1?.32f:j==2?.68f:j==3?.88f:j==4?.93f:1f;
                    var m=Bezier(top,fold,end,t);
                    float w=half*(j==0?.62f:j==1?1:j==2?.86f:j==3?.59f:j==4?.54f:.28f);
                    for(int i=0;i<7;i++)
                    {
                        float x=(i-3)/3f;
                        float crest=Mathf.Cos(x*Mathf.PI*2);
                        float cut=x*x*half*.52f*t;
                        var dye=i==0||i==6||j==4?edge:j==0||j==5?shade:Color.Lerp(shade,fabric,.68f+.31f*crest);
                        int k=Point(m+V(x*w,cut,(crest*.18f-x*x*.31f)*w),dye);
                        if(i>0&&j>0){Face(k-8,k,k-7);Face(k-8,k-1,k);}
                    }
                }
            }


            // Narrow triangular sockets follow the temples instead of
            // flattening a single emblem across the front of every face.
            // A linked chain of overlapping locks. Each course crosses the
            // previous one, tapering into a metal ferrule and a loose tail.
            private void Plait(Vector3 from,Vector3 to,Vector3 outwards,int courses,float r,
                Color dark,Color mid,Color light,Color clasp)
            {
                var dy=(to-from)*(1f/courses);
                for(int j=0;j<courses;j++)
                {
                    var p=from+dy*j;
                    var dx=outwards*((j%2==0?1:-1)*r*(1f-.4f*j/courses));
                    Quill(p+dx*.74f,p+dy*.57f+Z*r,p+dy*1.52f-dx, X,r*.95f,r*.8f,
                        dark,j%2==0?light:mid,dark);
                }
                Cab(to,r*1.14f,r*.81f,r*1.14f,brass,clasp,sun,6);
                Quill(to,to+dy*1.4f+outwards*r,to+dy*2.7f-outwards*r,X,r,r,dark,mid,light);
            }

            // Model the eye as two nested, almond-shaped strips with a
            // tapered lid, a coloured iris, a pupil and a separate catchlight.
            private void Gaze(int s,Vector3 center,float size,bool dark,Color iris,Color hair)
            {
                Vector3 At(float x,float y,float z) => center+V(s*x,y,z)*size;
                Color ink=C(0x301c30), ivory=C(0xffedd7);
                // Two socket strips turn back into the temple. The outer
                // edge penetrates the cheek, even on the broad duelist head,
                // to keep a three-quarter view free of floating eyeliner.
                int socket=pos.Count;
                Color shadow=dark?C(0x9b624e):C(0xc3836a);
                Color lidTint=size>.90f?C(0xf6a57a):size<.55f?C(0xc99289):C(0xc58a72);
                for(int lid=0;lid<2;lid++)
                {
                    for(int i=0;i<=10;i++)
                    {
                        float t=i*.1f;
                        float x=(t-.5f)*(lid==0?81:72);
                        float h=Mathf.Sin(t*Mathf.PI);
                        float z=-(t-.24f)*(t-.24f)*(size>.8f?45:39)+lid*2;
                        float slope=(t-.5f)*(dark?17:8);
                        float y=(dark?8:11)*h+(lid==0?3*h+1:0);
                        Color col=lid==0?ink:Color.Lerp(C(0xc89378),ivory,h);
                        int top=Point(At(x,slope+y+1,z),col);
                        Point(At(x,slope-y*.73f-1,z),col);
                        if(i==0)continue;
                        if(s==1){Face(top-2,top-1,top);Face(top,top-1,top+1);}
                        else {Face(top-2,top,top-1);Face(top,top+1,top-1);}
                    }
                }
                for(int side=0;side<2;side++)
                {
                    for(int i=0;i<=10;i++)
                    {
                        float t=i*.1f;
                        float x=(t-.5f)*87;
                        float y=(t-.5f)*(dark?17:8)+(side==0?1:-1)*(3+20*Mathf.Sin(t*Mathf.PI));
                        // Duplicate the rim for a hard paint boundary.
                        // Skin tone follows the lining as it closes.
                        int k=Point(pos[socket+side+2*i]*1000f,lidTint);
                        int j=Point(At(x,y,-22-56*(t-.28f)*(t-.28f)),shadow);
                        if(i==0)continue;
                        if((side==0)==(s>0)){Face(k-2,k,j);Face(k-2,j,j-2);}
                        else {Face(k-2,j,k);Face(k-2,j-2,j);}
                    }
                }
                int pupil=pos.Count;
                Cab(At(-3,1,3),11*size,12*size,4*size,ink,iris,ink,6);
                Cab(At(-3,2,6),5*size,8*size,2*size,ink,night,ink,5);
                Gem(At(-4-3*s,5,8),2.6f*size,2.7f*size,2*size,cream,ice,cream);
                int brow=pos.Count;
                if(size>.9f) // The older faces already have a separate sculpted brow.
                    Quill(At(-35,17,1),At(9,dark?42:36,3),At(52,29,-35),Y,
                        6*size,5*size,ink,hair,hair);
                CutLids(socket,pupil,brow,s,center,size,dark);
            }

            // The stance offsets differ between source rigs. Keep the
            // turned toe, layered vamp and overhanging trim on the foot bone.
            private void Boots(string id)
            {
                (int width,int x,int z,int step,Color leather,Color trim,Color point)=id switch
                {
                    "gorn"=>(101,189,228,0,ash,brass,gold),
                    "tikhon"=>(76,190,236,95,C(0x0b434b),gold,sun),
                    "iskra"=>(73,144,192,69,C(0x25297c),silver,ice),
                    "omela"=>(73,144,192,69,C(0x492531),C(0x328549),C(0xbde745)),
                    "strizh"=>(81,189,245,95,C(0x0d4046),C(0x1da391),sun),
                    "lada"=>(83,189,238,95,C(0x612333),C(0xca7331),cream),
                    "mgla"=>(74,189,203,95,night,C(0x592182),C(0xff5489,.73f)),
                    "veya"=>(91,150,225,0,C(0x15344a),brass,sun),
                    _=>(91,150,225,0,night,iron,silver)
                };
                for(int s=-1;s<=1;s+=2)
                {
                    On(s<0?"Foot.L":"Foot.R");
                    var toe=V(x*s,74,z-(s>0?step:0));
                    Cab(toe-Z*65,width,60,92,leather,leather,trim);
                    Gem(toe+Z*25+Y*12,width*.41f,36,14,leather,trim,point);
                    for(int j=-1;j<=1;j+=2)
                        Quill(toe+V(j*width*.73f,-7,-107),toe+V(j*width*1.03f,56,-31),
                            toe+V(0,id=="tikhon"?84:29,34),Y,22,18,leather,trim,point);
                }
            }

            private void Duelist(bool solar)
            {
                On("Head");
                var shade=C(0xa1523f);
                var cheek=C(0xf4af80);
                var bloom=C(0xffcd98);
                var umber=C(0x9a3925);
                var copper=C(0xe16c24);
                var honey=C(0xffbb5b);
                var teal=C(0x137481);
                var sky=C(0x6afffa,1f);
                var plum=C(0x591e31);
                var ruby=C(0xea2437,.55f);
                var ember=C(0xff603b,1f);
                // Chin, cheekbones, brow and temples. Side planes carry a
                // warm-to-cool gradient, with a warmer wash on the cheeks.
                int start=pos.Count;
                const int slices=24;
                void Ring(int y,int width,int depth,int z,Color paint)
                {
                    int ring=pos.Count;
                    for(int i=0;i<slices;i++)
                    {
                        float angle=i*2f*Mathf.PI/slices;
                        float side=Mathf.Sin(angle),front=Mathf.Cos(angle);
                        float shadow=Mathf.Clamp01((1f-front)*.56f);
                        Point(V(width*side,y,z+depth*front),Color.Lerp(paint,shade,shadow));
                    }
                    if(ring>start)Join(ring-slices,slices);
                }
                Ring(1566,solar?32:47,63,45,shade);
                Ring(1586,solar?64:75,97,36,cheek);
                Ring(1628,solar?97:109,122,22,cheek);
                Ring(1674,130,134,13,C(0xf5a278));
                Ring(1708,135,134,8,cheek);
                Ring(1742,138,143,3,bloom);
                Ring(1798,135,142,-6,cheek);
                Ring(1850,101,110,-12,shade);
                Ring(1881,45,53,-16,shade);
                Cap(start,slices,true);
                Cap(pos.Count-slices,slices,false);
                for(int s=-1;s<=1;s+=2)
                {
                    Cab(V(s*131,1681,1),20,41,26,shade,cheek,bloom,6);
                    Gaze(s,V(s*54,1709,141),.94f,!solar,solar?C(0xbc581b):ruby,solar?umber:night);
                    Gem(V(147*s,1637,32),13,39,12,solar?brass:plum,solar?gold:ruby,solar?sky:ember);
                }
                if(solar)
                {
                    Cab(V(0,1678,138),12,38,16,shade,cheek,bloom);
                    Cab(V(0,1661,146),16,10,15,shade,cheek,bloom);
                    int lips=pos.Count;
                    for(int s=-1;s<=1;s+=2)
                    {
                        Quill(V(0,1633,149),V(16*s,1637,149),V(36*s,1634,139),Y,4,4,plum,C(0xb84444),plum);
                        Quill(V(0,1628,148),V(16*s,1624,151),V(36*s,1634,139),Y,4,3,C(0xe67162),C(0xeb7469),shade);
                    }
                    CutSmile(lips,36f);
                    // Gathered copper topknot, high side sweep and two
                    // face-framing strands. Keep the forehead open in profile.
                    Cab(V(0,1802,-49),163,128,165,umber,copper,honey,16);
                    Cab(V(0,1898,-76),97,54,94,brass,gold,sun,12);
                    Cab(V(-8,1960,-116),129,110,135,umber,copper,honey,14);
                    for(int i=-2;i<=2;i++)
                    {
                        Quill(V(44*i,1904,11-7*i*i),V(70*i-51,1991,85-10*i*i),
                            V(36*i-21,2070-i*i*8,-106),X,46,24,umber,copper,honey);
                        Quill(V(31*i,1794,126-i*i*18),V(57*i-51,1864,179-i*i*32),
                            V(21*i,1910,-8),X,39,23,umber,copper,honey);
                    }
                    for(int s=-1;s<=1;s+=2)
                    {
                        for(int i=0;i<4;i++)
                        {
                            Quill(V(s*(52+i*33),1791-i*24,104-i*44),V(191*s,1898-i*35,55-i*92),
                                V(s*58,1915,-96),X,46,33,umber,copper,honey);
                            Quill(V(82*s,1947,-76-i*35),V((143+i*12)*s,2022-i*29,-167-i*39),
                                V(s*(46+i*31)-92,1902-i*49,-346+i*9),X,56,46,umber,copper,honey);
                        }
                        Quill(V(94*s,1809,65),V(175*s,1703,108),V(117*s,1503,138),X,24,29,umber,copper,honey);
                        Quill(V(2*s,1758,153),V(95*s,1789,146),V(174*s,1849,21),Y,24,18,brass,gold,sun);
                        Quill(V(31*s,1787,145),V(100*s,1810,117),V(105*s,1876,39),X,31,14,brass,cream,sun);
                    }
                    Gem(V(0,1785,151),41,60,24,brass,gold,sun);
                    Gem(V(0,1785,171),22,36,16,teal,sky,ice);
                }
                else
                {
                    // Layered lower mask and an open visor. Separate pale
                    // temple guards from the dark swept silhouette behind it.
                    Cab(V(0,1810,-53),162,144,167,night,iron,night,16);
                    Cab(V(0,1625,34),142,82,134,night,C(0x192138),iron,12);
                    Gem(V(0,1645,165),25,48,20,plum,ruby,ember);
                    Gem(V(0,1794,151),29,45,16,plum,ruby,ember);
                    for(int s=-1;s<=1;s+=2)
                    {
                        Quill(V(8*s,1669,159),V(93*s,1642,162),V(s*153,1708,30),Y,28,21,night,iron,night);
                        Quill(V(0,1768,151),V(81*s,1774,143),V(167*s,1855,48),Y,33,24,iron,silver,ice);
                        Quill(V(135*s,1643,60),V(171*s,1767,47),V(s*189,1883,-68),X,24,47,night,iron,silver);
                        for(int i=0;i<5;i++)
                            Quill(V((23+i*28)*s,1801-i*17,91-i*26),V((83+i*32)*s,1932-i*22,31-i*38),
                                V((55+44*i)*s,2033-i*51,-158-i*17),X,56,43,night,C(0x20243d),C(0x546887));
                    }
                    Quill(V(0,1815,88),V(-40,1965,68),V(3,2059,-77),X,56,44,night,C(0x232b44),iron);
                }
                On("Chest");
                Cab(V(0,1519,0),166,70,153,solar?teal:plum,solar?teal:ruby,solar?gold:plum,14);
                Cab(V(0,1469,8),194,74,186,solar?night:plum,solar?teal:plum,solar?cream:ruby,14);
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(39*s,1315,214),V(126*s,1375,201),V(236*s,1489,112),
                        Y,42,24,solar?teal:night,solar?cream:iron,solar?gold:silver);
                    Flute(V(60*s,1266,176),V(162*s,1272,198),V(235*s,1421,87),
                        8,14,7,solar?teal:night,solar?gold:plum,solar?sun:ruby);
                    On("Hips");
                    Silk(V(134*s,894,180),V(241*s,750,172),
                        V((285-16*s)*s,solar?487:591,199),64,solar?night:plum,solar?teal:ruby,solar?gold:iron);
                    On(s<0?"Shin.L":"Shin.R");
                    Cab(V(s*152,513,81),93,118,68,night,solar?teal:iron,solar?gold:silver);
                    Gem(V(s*152,519,145),38,74,16,solar?brass:plum,solar?gold:ruby,solar?sky:ember);
                    On("Chest");
                }
                for(int s=-1;s<=1;s+=2)
                {
                    Shoulder(s);
                    if(solar)
                    {
                        Cab(V(s*263,1429,-5),145,92,147,teal,cream,sun,10);
                        for(int i=0;i<3;i++)
                            Quill(V(s*236,1429-i*43,63),V(s*368,1467-i*47,81),
                                V(s*(424-i*12),1576-i*66,-71),Z,82,33,brass,cream,gold);
                    }
                    else
                    {
                        for(int i=0;i<3;i++)
                            Quill(V(s*212,1413-i*41,-49),V(s*336,1464-i*37,35),
                                V(s*(486-i*17),1588-i*62,-116),Z,145,51,night,iron,i==0?ruby:silver);
                    }
                    On(s<0?"Fore.L":"Fore.R");
                    Cab(V(s*332,1129,87),88,99,113,solar?teal:night,solar?cream:iron,solar?gold:ruby);
                    if(!solar)
                    {
                        On(s<0?"Hand.L":"Hand.R");
                        // The scabbard-shaped spine thins out before the
                        // cutting tip. A second bevel follows the recurved edge.
                        var tip=V(515*s,1189,1092);
                        var hilt=V(346*s,1016,334);
                        Cab(hilt,69,67,61,night,iron,silver);
                        for(int j=-1;j<=1;j+=2)
                        {
                            Quill(hilt,V(470*s,1016+178*j,415),V(430*s,1016+138*j,543),X,
                                55,36,night,iron,ruby);
                            Flute(hilt+Y*(41*j),V(356*s,976+119*j,878),tip,
                                24,19,3,plum,j<0?ruby:silver,j<0?ember:ice);
                            Gem(hilt+Y*(65*j)+Z*25,33,52,29,plum,ruby,ember);
                        }
                        Flute(hilt,V(383*s,991,898),tip,31,42,3,iron,plum,ruby);
                        for(int i=0;i<5;i++)
                            Gem(V((367+9*i)*s,1071+7*i,543+i*66),17,26,35,night,ruby,ember);
                    }
                    On("Cloak");
                    // Rows of braid on the upper cape join the loose hem.
                    Flute(V(s*123,1441,-117),V(s*247,1328,-278),V(s*172,1065,-303),
                        21,32,16,solar?teal:night,solar?cream:iron,solar?gold:silver);
                    Quill(V(s*173,1265,-221),V(s*159,1175,-328),V(0,1045,-339),Y,
                        43,19,solar?teal:night,solar?cream:iron,solar?gold:ruby);
                    On("Hem");
                    Cab(V(s*225,710,-380),63,143,54,solar?teal:night,solar?teal:plum,solar?gold:silver);
                    Silk(V(s*173,1058,-211),V(s*311,826,-319),V(s*323-29,solar?389:284,-421),
                        91,solar?night:plum,solar?teal:ruby,solar?gold:iron);
                    Quill(V(0,1057,-315),V(s*96,900,-351),V(s*67,674,-423),X,
                        79,26,solar?night:plum,solar?teal:ruby,solar?gold:iron);
                }
                if(solar)
                {
                    On("Hand.L");
                    for(int s=-1;s<=1;s+=2)
                    {
                        var bow=V(-346,1016,284);
                        var nock=bow+V(0,693*s,-47);
                        Flute(bow+Y*(133*s),bow+V(0,376*s,381),nock,18,39,7,teal,gold,sun);
                        for(int i=-1;i<=1;i++)
                        {
                            var point=bow+V(0,(246+31*i)*s,134);
                            Quill(point,point+V(-95,145*s,32),point+V(-121+43*i,268*s,-99),
                                X,39,16,teal,cream,gold);
                        }
                        Gem(bow+V(0,315*s,182),44,66,21,brass,sky,ice);
                    }
                }
            }

            private void Crucible()
            {
                Color coal=C(0x282136,.56f), slag=C(0x882022,.52f), vermilion=C(0xea3c19,.33f);
                Color lava=C(0xff4315,1),hot=C(0xffde55,1),hair=C(0x41182a);
                On("Head");
                // Split copper beard, braided temples and a riveted brow.
                for(int i=-2;i<=2;i++)
                    Quill(V(41*i,1534,112-7*i*i),V(60*i,1430,207-12*i*i),
                        V(47*i,1302+32*i*i,185-16*i*i),X,46,46,hair,C(0x8e3824),C(0xe57931));
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(0,1546,149),V(62*s,1527,184),V(156*s,1563,109),Y,24,17,ash,brass,gold);
                    Flute(V(114*s,1637,48),V(159*s,1533,89),V(112*s,1424,107),28,24,11,coal,brass,gold);
                    Quill(V(3*s,1634,139),V(112*s,1677,148),V(151*s,1687,-38),Y,34,21,brass,slag,gold);
                    Quill(V(102*s,1665,32),V(187*s,1743,-59),V(164*s,1844,-122),X,52,32,iron,brass,sun);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    Gaze(s,V(47*s,1583,145),.83f,true,C(0xe69725),hair);
                    Quill(V(9*s,1593,151),V(61*s,1622,143),V(111*s,1615,71),Y,12,10,hair,hair,brass);
                    Quill(V(3*s,1547,168),V(81*s,1513,213),V(169*s,1591,112),Y,22,18,
                        hair,C(0xad4a27),C(0xe89a4e));
                    Plait(V(76*s,1535,158),V(47*s,1366,212),s*X,6,20,hair,ash,C(0xc1652c),gold);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    // Riveted cheek guards and a charred leather beard binding.
                    Flute(V(104*s,1574,81),V(147*s,1503,138),V(93*s,1410,161),
                        18,23,8,coal,slag,brass);
                    Gem(V(119*s,1535,139),14,22,11,coal,brass,hot);
                    Quill(V(18*s,1515,140),V(72*s,1453,215),V(42*s,1341,217),X,27,17,ash,hair,brass);
                }
                Gem(V(0,1648,150),36,62,29,ash,gold,hot);
                On("Chest");
                Cab(V(0,1186,218),105,127,41,ash,coal,brass);
                Arc(V(0,1192,254),X,Y,74,14,0,360,gold,brass,10);
                Gem(V(0,1195,271),49,75,27,slag,lava,hot);
                for(int s=-1;s<=1;s+=2)
                    Flute(V(185*s,1432,33),V(143*s,1320,191),V(55*s,1185,234),36,30,14,coal,brass,gold);
                On("ApronTop");
                Silk(V(0,974,240),V(-24,845,258),V(8,654,247),108,ash,vermilion,gold);
                On("ApronHem");
                for(int s=-1;s<=1;s+=2)
                    Silk(V(124*s,734,218),V(167*s,532,268),V(199*s,281,210),86,coal,slag,brass);
                for(int s=-1;s<=1;s+=2)
                {
                    Shoulder(s);
                    Cab(V(s*302,1378,-9),201,163,199,ash,coal,brass,10);
                    Cab(V(s*293,1445,-22),182,134,187,slag,vermilion,gold,10);
                    for(int i=-1;i<=1;i++)
                        Quill(V(s*205,1484,73*i),V(s*380,1610,137*i),
                            V(s*541,1387+45*i,171*i-50),Z,72,48,brass,coal,gold);
                    Gem(V(322*s,1439,166),54,88,44,slag,lava,hot);
                    On(s<0?"Fore.L":"Fore.R");
                    Cab(V(398*s,1120,79),103,101,125,coal,iron,brass);
                    Quill(V(407*s,1221,86),V(486*s,1222,127),V(432*s,1155,266),X,70,44,iron,slag,gold);
                    On(s<0?"Shin.L":"Shin.R");
                    Cab(V(s*184,464,61),103,101,106,coal,iron,brass);
                    Quill(V(s*185,471,112),V(s*191,358,201),V(s*183,168,113),X,84,38,
                        iron,slag,brass);
                    Gem(V(s*185,478,165),35,56,19,slag,lava,hot);
                }
                // The striking faces follow the hammer bone even during windup.
                On("Hammer");
                var hub=V(653,1614,487);
                Cab(hub,143,127,43,ash,coal,brass,10);
                Arc(hub+Z*39,X,Y,93,15,0,360,sun,brass,12);
                Gem(hub+Z*45,72,95,34,slag,lava,hot);
                for(int s=-1;s<=1;s+=2)
                {
                    int x=s<0?422:874,y=s<0?1538:1669;
                    for(int i=-1;i<=1;i++)
                        Quill(V(x-s*96,y+40*i,466),V(x,y+87*i,526),V(x+s*92,y+134*i,457),Y,
                            39,24,slag,brass,hot);
                    Quill(V(x-s*96,y+109,350),V(x+s*60,y+219,331),
                        V(x+s*132,y+179,294),Z,110,59,coal,iron,gold);
                }
                // Twin exhaust grilles straddle the heat sink. Molten
                // seams run perpendicular to the heavy, tilted hammer head.
                for(int s=-1;s<=1;s+=2)
                {
                    On("Hammer");
                    var a=V(.96f,.28f,0); var b=V(-.28f,.96f,0);
                    for(int i=0;i<4;i++)
                    {
                        var center=hub+a*((125+i*35)*s);
                        Flute(center-126*b-Z*53,center+Z*71,center+126*b-Z*58,
                            21,17,21,slag,coal,iron);
                        Quill(center-93*b,center+Z*80,center+93*b,a,9,8,slag,lava,hot);
                    }
                    var end=hub+a*(302*s);
                    Flute(end-Z*37,end-Z*233,end-Z*351,27,42,19,brass,gold,ash);
                    for(int j=-1;j<=1;j++)
                        Gem(end+b*(j*71)+Z*11,18,26,24,coal,brass,sun);
                    Shoulder(s);
                    for(int j=-2;j<=2;j++)
                        Gem(V(s*(302+50*j),1369+9*j*j,164-13*j*j),21,22,32,ash,brass,sun);
                }
                On("Hammer");
                Gem(V(429,883,238),68,94,63,ash,lava,hot);
            }

            private void SunBell()
            {
                Color jade=C(0x0d6070), teal=C(0x29b6a2), honey=C(0xeb701b), linen=C(0xffecbc);
                Color amber=C(0xff9813,1), white=C(0xffeb80,1);
                On("Head");
                Arc(V(0,1655,-155),X,Y,252,18,0,360,sun,brass,24);
                Arc(V(0,1655,-155),X,Y,206,7,0,360,white,gold,20);
                for(int i=0;i<9;i++)
                {
                    float a=i*Mathf.PI/8;
                    var r=V(Mathf.Cos(a),Mathf.Sin(a),0);
                    var p=V(0,1655,-155)+r*246;
                    Quill(p-r*6,p+r*45+Z*26,p+r*(i%2==0?100:69),V(-r.y,r.x,0),30,16,brass,gold,sun);
                }
                Cab(V(0,1752,-18),159,82,149,brass,jade,gold,12);
                Cab(V(0,1810,-28),102,60,101,honey,gold,sun,8);
                Gem(V(0,1860,-33),36,63,35,brass,amber,white);
                Gem(V(0,1718,131),46,76,15,brass,teal,white);
                for(int s=-1;s<=1;s+=2)
                {
                    Gaze(s,V(39*s,1594,99),.63f,false,honey,silver);
                    // Tufted moustache breaks up the square source beard.
                    for(int j=0;j<3;j++)
                        Quill(V(9*s,1555-j*7,131),V((71+j*5)*s,1553-j*9,183),
                            V((135-j*5)*s,1575-j*31,103),Y,17,21,silver,cream,ice);
                    Quill(V(18*s,1615,109),V(67*s,1628,128),V(128*s,1637,61),Y,11,15,iron,cream,ice);
                    Quill(V(61*s,1547,87),V(100*s,1408,228),V(42*s,1238,257),X,57,38,iron,silver,cream);
                    Flute(V(103*s,1607,15),V(167*s,1503,138),V(144*s,1390,132),25,27,12,brass,jade,teal);
                    Gem(V(146*s,1395,138),24,54,24,brass,gold,sun);
                    Quill(V(67*s,1719,-51),V(143*s,1807,-165),V(174*s,1841,-156),X,
                        32,14,brass,gold,sun);
                }
                Quill(V(0,1519,137),V(0,1363,277),V(0,1167,296),X,81,39,iron,silver,cream);
                On("Chest");
                for(int s=-1;s<=1;s+=2)
                {
                    Silk(V(s*138,1288,143),V(s*176,864,288),V(s*246,264,248),75,jade,teal,sun);
                    for(int i=0;i<5;i++)
                        Cab(V(s*(161-24*i),1358-49*i,144+i*29),41,42,41,ash,i%2==0?brass:jade,gold,6);
                }
                Arc(V(0,1090,250),X,Y,100,16,0,360,brass,sun,12);
                Gem(V(0,1090,267),79,143,44,brass,amber,white);
                for(int s=-1;s<=1;s+=2)
                {
                    Shoulder(s);
                    for(int i=0;i<3;i++)
                    {
                        var p=V(s*(205+48*i),1435-49*i,0);
                        Quill(p+V(-71*s,16,0),p+V(124*s,129,0),p+V(193*s,-33,-127),
                            Z,205-19*i,73,brass,i==0?linen:jade,gold);
                    }
                    Cab(V(271*s,1434,100),104,72,74,ash,gold,sun);
                    On(s<0?"Fore.L":"Fore.R");
                    Cab(V(s*357,1112,68),113,117,133,jade,honey,linen);
                }
                On("Staff");
                var orb=V(441,1723,253);
                Arc(orb,X,Y,184,19,0,360,brass,gold,18);
                Arc(orb,X,Y,132,11,0,360,gold,white,16);
                for(int i=0;i<6;i++)
                {
                    float t=i*Mathf.PI/3;
                    var r=V(Mathf.Sin(t),Mathf.Cos(t),0);
                    Gem(orb+181*r,29,53,35,brass,amber,white);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    Flute(V(408,1405,251),V(420+s*183,1575,250),orb+X*(182*s),26,35,18,brass,jade,gold);
                    Flute(orb+154*s*X-Y*85,orb+V(164*s,-174,28),orb+V(153*s,-256,11),7,8,7,gold,honey,brass);
                    Gem(orb+V(153*s,-268,11),29,63,30,jade,amber,white);
                }
                On("Lantern");
                // Brass ribs follow the cage, so the six windows retain
                // their borders as the lantern swings on its own joint.
                var lamp=V(-402,846,298);
                for(int i=0;i<6;i++)
                {
                    float t=i*Mathf.PI/3;
                    var r=V(Mathf.Sin(t),0,Mathf.Cos(t));
                    Flute(lamp+Y*153+r*117,lamp+r*181,lamp-Y*141+r*96,13,16,11,brass,gold,sun);
                    Gem(lamp+r*149,27,64,26,jade,amber,white);
                }
                On("Head");
                for(int s=-1;s<=1;s+=2)
                {
                    Plait(V(43*s,1496,177),V(33*s,1292,281),X*s,5,21,iron,silver,cream,gold);
                    Quill(V(2*s,1527,161),V(11*s,1343,331),V(4*s,1193,296),X,18,14,
                        silver,cream,sun);
                }
                On("Lantern");
                Cab(V(-402,995,298),162,70,165,ash,jade,gold,10);
                Cab(V(-402,704,298),132,53,133,jade,brass,sun,10);
                Gem(V(-402,635,298),52,100,52,honey,amber,white);
            }


            private void Windfeather()
            {
                Color spruce=C(0x0b3847), jade=C(0x117772,.32f), turquoise=C(0x30cfbc,.42f);
                Color silk=C(0x96edcc), mint=C(0x27ffa5,1), ivory=C(0xe4ffd3,1);
                On("Head");
                for(int s=-1;s<=1;s+=2)
                {
                    Gaze(s,V(s*38,1610,98),.66f,true,C(0x10886a),spruce);
                    Quill(V(10*s,1623,103),V(49*s,1641,102),V(95*s,1635,51),Y,8,6,night,spruce,jade);
                    // Painted tear lines continue the feather motif.
                    for(int j=0;j<2;j++)
                        Quill(V((62+j*8)*s,1593,91-j*9),V((49+13*j)*s,1570,105-j*10),
                            V((32+16*j)*s,1554-j*12,105-j*9),Y,5,4,spruce,jade,turquoise);
                    Quill(V(73*s,1655,69),V(99*s,1577,135),V(111*s,1489,89),X,22,16,night,spruce,gold);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(96*s,1572,47),V(145*s,1519,92),V(149*s,1432,81),Y,31,16,spruce,jade,silk);
                    Quill(V(115*s,1596,24),V(171*s,1552,76),V(222*s,1527,18),Y,24,13,jade,silk,gold);
                }
                Quill(V(0,1702,102),V(0,1645,162),V(0,1612,130),X,32,14,spruce,gold,sun);
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(0,1657,128),V(112*s,1761,175),V(167*s,1747,-60),Y,35,23,
                        jade,brass,sun);
                    for(int j=0;j<3;j++)
                        Quill(V(112*s,1592+j*56,33),V(206*s,1631+j*111,-120),
                            V((178+31*j)*s,1689+j*128,-277-j*21),Y,52,29,spruce,j==1?jade:turquoise,j==1?gold:silk);
                }
                Gem(V(0,1682,145),36,61,23,spruce,mint,ivory);
                // Folded flight feathers overlap the hem at the back and
                // swing from the existing cape joints in the run cycle.
                On("CapeTop");
                for(int i=-2;i<=2;i++)
                    Quill(V(i*65,1394,-83),V(i*124,1286,-343),V(i*132,983+41*i*i,-467+35*i*i),
                        X,89,35,spruce,i%2==0?jade:silk,gold);
                On("CapeHem");
                for(int i=-2;i<=2;i++)
                    Quill(V(i*90,1122,-355),V(i*157,877,-561),
                        V(i*208,457+72*i*i,-662+46*i*i),X,129,50,spruce,i%2==0?jade:turquoise,silk);
                On("Chest");
                Cab(V(0,1331,157),115,89,32,brass,spruce,gold);
                Gem(V(0,1335,196),41,76,21,jade,mint,ivory);
                for(int s=-1;s<=1;s+=2)
                {
                    for(int j=0;j<3;j++)
                    {
                        Quill(V(3*s,1014+j*72,160),V(125*s,1086+j*78,213),
                            V(205*s,1211+j*77,74),Y,49,26,spruce,j==2?gold:jade,silk);
                    }
                    On("Hips");
                    Silk(V(106*s,942,116),V(197*s,696,179),V(278*s,439,46),98,spruce,jade,gold);
                    On(s<0?"Shin.L":"Shin.R");
                    var knee=V(163*s,464,s<0?40:-38);
                    Cab(knee,92,79,85,spruce,jade,gold);
                    Quill(knee+Z*71,knee+V(124*s,-58,150),knee+V(57*s,-213,78),X,71,29,
                        spruce,jade,turquoise);
                    Shoulder(s);
                    Cab(V(s*244,1363,-17),145,125,133,spruce,jade,gold,9);
                    for(int j=0;j<4;j++)
                        Quill(V(175*s,1421-j*34,38),V((291+j*47)*s,1508-j*29,141-j*72),
                            V((408+j*58)*s,1331+j*55,-53-j*101),Z,109,48,spruce,j==0?cream:jade,j==0?gold:turquoise);
                    On(s<0?"Fore.L":"Fore.R");
                    Quill(V(349*s,1112,190),V(s*483,1151,43),V(s*455,1281,-129),X,86,52,
                        spruce,jade,gold);
                    On("Chest");
                }
                On("Bow");
                var hub=V(-439,1099,364);
                Cab(hub,90,119,61,brass,jade,sun);
                Gem(hub+Z*63,59,106,38,spruce,mint,ivory);
                for(int s=-1;s<=1;s+=2)
                {
                    // Inlaid bow limbs wrap the original recurved profile.
                    Quill(hub,V(-478,1096+379*s,675),V(-491,1096+671*s,435),X,
                        67,56,brass,jade,gold);
                    Flute(hub+Z*41,V(-486,1096+410*s,804),V(-483,1096+658*s,444),
                        8,14,4,gold,mint,sun);
                    for(int i=0;i<3;i++)
                        Quill(V(-455,1096+(144+100*i)*s,402+58*i),
                            V(-621,1096+(232+126*i)*s,481+67*i),
                            V(-706+i*31,1096+(396+128*i)*s,459+47*i),X,58,27,
                            spruce,i==1?cream:turquoise,gold);
                }
                // Gold spines in the swept feathers of the longbow.
                for(int s=-1;s<=1;s+=2)
                {
                    for(int i=0;i<3;i++)
                    {
                        var a=V(-455,1096+(144+100*i)*s,402+58*i);
                        var b=V(-621,1096+(232+126*i)*s,481+67*i);
                        var c=V(-706+i*31,1096+(396+128*i)*s,459+47*i);
                        Flute(a,b+Z*59,c,12,9,3,brass,gold,sun);
                        for(int j=0;j<3;j++)
                        {
                            var q=Bezier(a,b,c,.24f+j*.14f);
                            Quill(q,q+V(-71,31*s,16),q+V(-121,85*s,4),Y,27,12,spruce,jade,silk);
                        }
                    }
                    Arc(hub,X,Y,97,9,s<0?120:-60,120,gold,sun,12);
                    Quill(hub,V(-558,1099+52*s,499),V(-649,1099+33*s,414),Y,33,19,spruce,silk,gold);
                }
                On("Arrow");
                Gem(V(-302,1136,364),68,31,37,jade,mint,ivory);
            }

            private void NightVeil()
            {
                Color cloak=C(0x2a1549), grape=C(0x4c217c), magenta=C(0xa32a9a,.44f);
                Color amethyst=C(0x9357eb,.53f), dusk=C(0x26324e,.62f), rose=C(0xfd549d,1), pale=C(0xffc7ff,1);
                On("Head");
                for(int s=-1;s<=1;s+=2)
                {
                    Gaze(s,V(39*s,1609,102),.74f,true,rose,night);
                    Quill(V(13*s,1622,116),V(44*s,1638,126),V(91*s,1636,73),Y,8,5,night,grape,night);
                    Quill(V(56*s,1615,98),V(84*s,1623,106),V(101*s,1638,86),Y,5,5,night,night,magenta);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    // Interrupted silver seams frame the two eyes from above.
                    Quill(V(16*s,1615,132),V(77*s,1657,157),V(137*s,1677,72),Y,10,8,night,amethyst,silver);
                    Quill(V(17*s,1480,161),V(82*s,1530,146),V(119*s,1576,61),Y,14,9,night,grape,amethyst);
                }
                Quill(V(0,1575,117),V(0,1474,195),V(0,1383,123),X,86,39,night,dusk,amethyst);
                // A vented mask with swept-back cheek plates, separate
                // from the two hanging temple cords.
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(3*s,1563,143),V(82*s,1562,153),V(123*s,1595,61),Y,18,11,
                        night,grape,silver);
                    for(int j=0;j<4;j++)
                        Quill(V(4*s,1433+28*j,181+j*3),V(41*s,1455+28*j,197-j*2),
                            V((65+8*j)*s,1482+26*j,141-j*7),Y,12,12,night,dusk,j==3?rose:amethyst);
                    Plait(V(104*s,1574,76),V(128*s,1325,207),X*s,6,18,night,grape,amethyst,silver);
                }
                Gem(V(0,1507,204),12,48,13,grape,magenta,rose);
                Quill(V(0,1718,102),V(0,1784,-123),V(0,1679,-354),X,69,55,grape,magenta,amethyst);
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(0,1659,119),V(115*s,1691,163),V(149*s,1774,-52),Y,52,32,dusk,grape,silver);
                    Flute(V(s*101,1683,52),V(s*218,1761,-48),V(s*143,1946,-112),
                        55,42,3,dusk,amethyst,ice,7);
                    Quill(V(96*s,1578,62),V(162*s,1523,163),V(128*s,1266,215),X,34,32,
                        night,grape,amethyst);
                    Gem(V(130*s,1292,211),22,49,20,magenta,rose,pale);
                }
                Gem(V(0,1661,148),26,49,23,magenta,rose,pale);
                On("Chest");
                Quill(V(0,1101,143),V(0,1246,204),V(0,1369,132),X,77,32,night,grape,amethyst);
                for(int j=0;j<3;j++)
                    for(int s=-1;s<=1;s+=2)
                        Quill(V(5*s,1001+j*89,141),V(166*s,1116+j*102,155),
                            V(177*s,1246+j*92,8),Y,45,36,night,dusk,j==2?silver:amethyst);
                Gem(V(0,1218,212),38,86,17,grape,rose,pale);
                On("CapeTop");
                for(int s=-1;s<=1;s+=2)
                    Quill(V(113*s,1258,-94),V(211*s,1369,-274),V(267*s,1561,-252),X,
                        95,45,night,grape,amethyst);
                On("CapeHem");
                for(int j=-1;j<=1;j++)
                    Silk(V(118*j,962,-249),V(188*j,662,-450),V(374*j,209+114*j*j,-493),
                        152,night,grape,magenta);
                for(int s=-1;s<=1;s+=2)
                {
                    On("Hips");
                    Quill(V(s*46,930,87),V(241*s,810,144),V(219*s,535,82),X,91,36,dusk,grape,silver);
                    Shoulder(s);
                    for(int j=0;j<3;j++)
                        Quill(V(141*s,1373-j*46,32),V((269+j*69)*s,1455-j*28,49-j*33),
                            V((347+j*66)*s,1553-j*64,-200-j*44),Z,129,50,grape,dusk,j==0?magenta:amethyst);
                    Gem(V(279*s,1412,99),32,74,25,grape,rose,pale);
                    On(s<0?"Shin.L":"Shin.R");
                    int z=s<0?0:-81;
                    Quill(V(147*s,201,60+z),V(166*s,389,141+z),V(176*s,553,57+z),X,77,54,
                        night,dusk,amethyst);
                    On(s<0?"Claw.L":"Claw.R");
                    var grip=V(385*s,s<0?1112:1146,s<0?298:240);
                    var tip=V(492*s,s<0?1432:1528,735);
                    var crest=V(508*s,1167,674);
                    // Both crescents are carried by the matching animated
                    // blade joints, independent of the forearm guard.
                    Quill(grip,crest,tip,Y,83,56,night,dusk,silver);
                    Quill(grip+Y*9,crest+V(33*s,-66,40),tip+V(43*s,-66,32),Y,32,18,grape,magenta,rose);
                    Quill(grip,V(531*s,1221,353),V(653*s,1357,273),Z,78,42,dusk,grape,silver);
                    Gem(grip+V(57*s,23,44),38,74,40,grape,rose,pale);
                    Arc(grip+V(47*s,19,66),X,Y,82,14,s<0?51:-129,266,amethyst,silver,13);
                    for(int i=0;i<4;i++)
                    {
                        var claw=Bezier(grip,crest,tip,.11f+.149f*i);
                        Quill(claw,claw+V(119*s,39,14),claw+V(142*s,124,3),Y,35,24,
                            dusk,i%2==0?amethyst:magenta,silver);
                        Gem(claw+Y*54,19,37,29,night,magenta,rose);
                    }
                    // Jagged lining set back from the edge of the leading blade.
                    Flute(grip+Y*23,crest+V(19*s,152,31),tip,14,21,3,grape,amethyst,rose);
                    On(s<0?"Fore.L":"Fore.R");
                    Quill(V(s*331,1105,148),V(s*473,1172,-17),V(s*502,1275,-174),X,74,38,
                        night,dusk,amethyst);
                }
            }


            private void WinterHunt()
            {
                Color rust=C(0x923720), flax=C(0xeeb370), hide=C(0x442034), snow=C(0xffefd9);
                Color sable=C(0x342535), ochre=C(0xe26725), flame=C(0xff872c,1), spark=C(0xffef92,1);
                On("Head");
                for(int s=-1;s<=1;s+=2)
                {
                    Gaze(s,V(36*s,1610,94),.64f,false,C(0xc05c13),hide);
                    Quill(V(10*s,1622,99),V(51*s,1643,108),V(79*s,1629,68),Y,6,5,hide,rust,hide);
                    Plait(V(136*s,1519,48),V(162*s,1257,155),X*s,6,25,hide,rust,flax,gold);
                    for(int j=0;j<3;j++)
                        Quill(V((105+15*j)*s,1724+29*j,60-11*j),V((127+14*j)*s,1737+24*j,73-j*9),
                            V((146+9*j)*s,1772+26*j,26-9*j),X,12,9,hide,ochre,flax);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    // Side locks follow the cheek rather than the long braid.
                    for(int j=0;j<3;j++)
                        Quill(V((66+j*16)*s,1627,72-18*j),V((101+j*12)*s,1553,134-j*18),
                            V((97+j*8)*s,1464-j*34,91-j*8),X,17,16,hide,rust,flax);
                    Flute(V(48*s,1563,94),V(71*s,1553,84),V(74*s,1536,56),3,5,1,rust,ochre,flax);
                }
                Gem(V(0,1661,134),31,54,22,brass,flame,spark);
                Quill(V(0,1661,85),V(0,1794,78),V(0,1852,-144),X,86,47,rust,ochre,flax);
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(0,1658,129),V(69*s,1723,132),V(171*s,1738,-28),Y,57,38,sable,rust,flax);
                    Quill(V(94*s,1669,23),V(158*s,1751,-2),V(180*s,1882,-48),X,72,48,
                        hide,snow,flax);
                    Quill(V(101*s,1698,58),V(151*s,1753,52),V(175*s,1849,-6),X,45,20,
                        sable,rust,ochre);
                    for(int j=0;j<3;j++)
                        Quill(V(91*s,1637-j*54,25),V((136+j*11)*s,1604-j*52,115),
                            V((216-j*23)*s,1561-j*75,36),Y,47,37,sable,j==0?rust:flax,snow);
                    // Bound side braids, separate from the wolf pelt.
                    Flute(V(123*s,1585,-23),V(211*s,1325,129),V(144*s,1137,175),29,33,12,
                        rust,ochre,brass);
                    Gem(V(147*s,1155,174),27,51,28,brass,flame,spark);
                }
                On("Chest");
                Cab(V(0,1331,141),117,86,54,hide,rust,gold);
                Gem(V(0,1332,192),53,72,36,brass,flame,spark);
                for(int s=-1;s<=1;s+=2)
                {
                    for(int i=0;i<4;i++)
                        Quill(V(i*47*s,1396,103-i*12),V((9+i*66)*s,1324,191-i*19),
                            V((41+i*65)*s,1197+i*30,135-i*22),X,54,44,hide,flax,snow);
                    On("Hips");
                    Silk(V(103*s,930,119),V(198*s,623,202),V(273*s,386,-42),90,hide,rust,flax);
                    for(int j=0;j<3;j++)
                        Quill(V((66+j*49)*s,948,126-j*37),V((97+j*65)*s,841,196-j*42),
                            V((126+j*82)*s,696-j*20,112-j*57),X,71,49,sable,rust,flax);
                    Shoulder(s);
                    // The larger left pauldron is the original wolf head.
                    // Preserve its snout and gild its cheek and fangs.
                    if(s<0)
                    {
                        Quill(V(-166,1458,156),V(-287,1617,242),V(-397,1484,183),Y,42,37,
                            hide,brass,flax);
                        for(int j=0;j<2;j++)
                            Quill(V(-324+81*j,1381,242),V(-361+125*j,1288,325),V(-327+86*j,1228,292),X,
                                21,19,brass,flax,snow);
                    }
                    else Cab(V(269,1366,-11),142,119,145,hide,brass,flax);
                    for(int j=0;j<4;j++)
                        Quill(V((184+18*j)*s,1410-j*25,-27),V((342+42*j)*s,1579-j*82,-24),
                            V((465+24*j)*s,1455-j*106,-106+j*38),Z,120-j*10,74,sable,j%2==0?rust:flax,snow);
                    On(s<0?"Fore.L":"Fore.R");
                    var cuff=V(369*s,s<0?1112:1147,s<0?115:73);
                    Cab(cuff,118,111,125,hide,rust,flax);
                    for(int j=-1;j<=1;j++)
                        Quill(cuff+V(47*j,72,19),cuff+V(59*j,155,-35),
                            cuff+V(76*j,151,-169),X,48,35,sable,flax,snow);
                    On(s<0?"Claw.L":"Claw.R");
                    var knuckle=V(394*s,s<0?1135:1170,s<0?288:225);
                    Cab(knuckle,97,51,83,hide,rust,gold);
                    for(int j=-1;j<=1;j++)
                    {
                        var root=knuckle+X*(62*j);
                        Quill(root,root+V(28*s,189,205),root+V(63*s+31*j,-94,359-39*j*j),Y,
                            53,27,sable,flax,snow);
                        Gem(root+V(0,47,32),21,34,21,brass,flame,spark);
                        Flute(root+Y*38,root+V(26*s,271,211),root+V(59*s+29*j,-56,337-38*j*j),
                            12,9,3,rust,ochre,flax);
                    }
                    On(s<0?"Shin.L":"Shin.R");
                    var knee=V(164*s,438,s<0?38:-42);
                    Cab(knee,99,96,98,hide,rust,flax);
                    for(int j=-1;j<=1;j++)
                        Quill(knee+V(46*j,21,58),knee+V(66*j,40,130),knee+V(87*j,123,88),X,
                            44,36,sable,flax,snow);
                    On("Chest");
                }
            }

            private void Tempest()
            {
                Color deep=C(0x211c69), blue=C(0x2851ad), sky=C(0x42caff,.47f), snow=C(0xefffff);
                Color arc=C(0x49d5ff,1), white=C(0xc5ffff,1);
                On("Head");
                // A windblown silver crest and swept crown, open across
                // the face. The long tail is skinned to the actual braid.
                Gem(V(0,1650,120),23,60,21,blue,arc,white);
                for(int s=-1;s<=1;s+=2)
                {
                    Gaze(s,V(s*37,1599,105),.60f,false,blue,deep);
                    // Silver temple strands alongside the swept side locks.
                    Quill(V(59*s,1697,82),V(142*s,1703,121),V(85*s,1550,76),X,17,12,silver,snow,ice);
                    Flute(V(94*s,1691,69),V(156*s,1641,80),V(111*s,1501,85),8,11,2,silver,cream,snow);
                    Quill(V(12*s,1641,107),V(67*s,1672,130),V(136*s,1718,16),Y,27,19,blue,gold,sun);
                    Quill(V(15*s,1618,108),V(62*s,1631,123),V(82*s,1627,59),Y,8,7,deep,blue,silver);
                    Gem(V(64*s,1563,83),9,19,17,deep,sky,arc);
                    Quill(V(102*s,1607,23),V(156*s,1516,117),V(127*s,1357,149),X,31,34,
                        silver,cream,snow);
                    Gem(V(s*134,1540,51),19,72,20,blue,arc,white);
                    for(int j=0;j<3;j++)
                        Quill(V(s*94,1677,51-39*j),V(s*(99+44*j),1793-j*31,65-83*j),
                            V(s*(130+j*64),1940-j*93,-52-96*j),X,42,28,deep,j==0?gold:sky,j==0?sun:ice);
                }
                for(int i=-1;i<=1;i++)
                    Quill(V(i*65,1712,-48),V(116*i,1876,-137),V(125*i-78,1806-79*i*i,-331),
                        X,69,65,blue,silver,snow);
                On("Braid");
                Plait(V(0,1612,-119),V(-221,1165,-401),X,7,49,blue,sky,snow,gold);
                for(int i=-1;i<=1;i++)
                    Quill(V(i*33,1636,-109),V(-253+86*i,1449,-346),V(-223+125*i,1042+41*i,-434),
                        X,72,39,sky,silver,snow);
                On("Chest");
                for(int s=-1;s<=1;s+=2)
                {
                    Quill(V(0,1106,158),V(s*85,1301,176),V(159*s,1401,78),X,61,42,deep,blue,gold);
                    Shoulder(s);
                    Cab(V(s*216,1354,-12),144,110,135,blue,silver,snow);
                    for(int j=0;j<4;j++)
                    {
                        var root=V((142+j*32)*s,1367-j*17,29-j*25);
                        Quill(root,V((342+j*38)*s,1448-j*20,41-j*51),
                            V((362+j*58)*s,1643-j*83,-94-j*81),Z,102,58,deep,j%2==0?sky:silver,snow);
                    }
                    Gem(V(254*s,1373,113),39,67,30,blue,arc,white);
                    On("SkirtFront");
                    Silk(V(117*s,928,118),V(302*s,557,318),V(387*s,173,189),121,deep,blue,gold);
                    Quill(V(104*s,798,117),V(179*s,743,265),V(285*s,543,257),X,108,49,
                        deep,blue,gold);
                    On("MantleHem");
                    Silk(V(163*s,834,-263),V(352*s,562,-504),V(438*s-63,241,-612),154,deep,sky,snow);
                    On("Chest");
                }
                Cab(V(0,1333,163),79,74,45,brass,blue,sun);
                Gem(V(0,1343,208),35,79,22,blue,arc,white);
                On("Astrolabe");
                var hub=V(-473,1354,288);
                Arc(hub,X,Y,248,14,0,360,gold,sky,24);
                Arc(hub,X,V(0,.69f,.72f),226,9,0,360,silver,arc,20);
                for(int j=0;j<8;j++)
                {
                    float t=j*Mathf.PI/4;
                    var r=V(Mathf.Sin(t),Mathf.Cos(t),0);
                    var center=hub+241*r;
                    var side=V(r.y,-r.x,0);
                    Quill(center-r*41,center+side*54+Z*42,center+r*(j%2==0?120:82),side,
                        47,31,blue,j%2==0?gold:sky,j%2==0?sun:ice);
                    Gem(center+Z*23,17,30,19,deep,arc,white);
                }
                // Suspended hour scale and partial arcs. Leave windows
                // between the ticks so the inner core remains legible.
                for(int i=0;i<24;i++)
                {
                    float a=i*Mathf.PI/12;
                    var r=V(Mathf.Sin(a),Mathf.Cos(a),0);
                    var tangent=V(r.y,-r.x,0);
                    Quill(hub+r*246,hub+r*224+Z*49,hub+r*(i%3==0?163:199)+Z*24,
                        tangent,i%3==0?18:9,10,deep,gold,sun);
                }
                for(int s=-1;s<=1;s+=2)
                    Arc(hub+Z*32,X,Y,167,10,s<0?188:8,103,silver,arc,9);
                On("Core");
                Gem(V(-492,1355,355),57,123,47,blue,arc,white);
                On("Fore.R");
                Cab(V(320,1101,76),88,97,93,deep,blue,sun);
                for(int i=-1;i<=1;i++)
                    Quill(V(322+i*43,1152,121),V(391+63*i,1279,66),V(432+89*i,1297,-110),X,
                        46,26,deep,sky,ice);
                On("Hand.R");
                Arc(V(388,1097,239),X,Z,101,9,0,360,gold,arc,14);
                Gem(V(388,1168,246),26,63,25,deep,arc,white);
            }


            private void Blackthorn()
            {
                Color bark=C(0x592033), rose=C(0xc62460), petal=C(0xff7992), leaf=C(0x0d6251),
                    vein=C(0x93d955), lichen=C(0x407c35), poison=C(0xbbff25,1), sap=C(0xffef65,1);
                void Bloom(Vector3 c,float radius,int petals)
                {
                    for(int i=0;i<petals;i++)
                    {
                        float a=i*2*Mathf.PI/petals;
                        var r=V(Mathf.Sin(a),Mathf.Cos(a),0);
                        Quill(c,c+radius*(.86f*r-.49f*Z),c+radius*(r+.18f*Z),
                            V(r.y,-r.x,0),radius*.39f,radius*.21f,bark,rose,petal);
                    }
                    Gem(c+Z*(radius*.21f),radius*.29f,radius*.39f,radius*.29f,brass,poison,sap);
                }
                On("Head");
                for(int s=-1;s<=1;s+=2)
                {
                    Gaze(s,V(s*37,1599,105),.60f,false,C(0x986021),bark);
                    for(int i=0;i<3;i++)
                        Gem(V(s*(47+i*7),1574+i*3,98-i*4),2,3,2,bark,vein,lichen);
                    Flute(V(87*s,1668,42),V(135*s,1503,180),V(88*s,1382,211),13,18,4,bark,rose,petal);
                    // Tree-coral crown, with a second branch at the fork.
                    Flute(V(s*96,1621,-48),V(s*266,1713,-112),V(208*s,1959,-146),
                        57,37,5,bark,brass,vein,7);
                    Flute(V(s*195,1781,-113),V(s*288,1778,-72),V(s*312,1888,-78),
                        27,19,4,bark,brass,vein);
                    Quill(V(157*s,1699,-41),V(233*s,1780,47),V(s*253,1908,-9),X,68,31,leaf,lichen,vein);
                    Quill(V(63*s,1719,19),V(163*s,1841,-83),V(s*137,1916,-167),X,78,40,leaf,lichen,vein);
                    Quill(V(13*s,1633,107),V(91*s,1702,139),V(177*s,1691,6),Y,32,31,bark,leaf,vein);
                    Quill(V(14*s,1619,108),V(62*s,1637,125),V(98*s,1623,62),Y,10,9,bark,leaf,lichen);
                    Quill(V(85*s,1612,43),V(173*s,1481,153),V(96*s,1304,216),X,55,50,bark,rose,brass);
                }
                Bloom(V(-137,1719,104),104,6);
                Gem(V(0,1647,126),26,56,22,leaf,poison,sap);
                On("Chest");
                Cab(V(0,1331,143),115,91,52,leaf,lichen,vein);
                Bloom(V(0,1319,212),109,6);
                for(int s=-1;s<=1;s+=2)
                {
                    for(int i=0;i<3;i++)
                        Quill(V(173*s,1325-i*75,48),V(142*s,1204-i*89,204),V(6*s,1154-i*80,176),Y,
                            60,28,bark,leaf,vein);
                    Shoulder(s);
                    for(int i=0;i<4;i++)
                        Quill(V(148*s,1369-i*33,4),V((299+i*52)*s,1528-i*35,39),
                            V((351+64*i)*s,1371-i*37,-189+i*47),Z,109,66,leaf,i%2==0?lichen:leaf,vein);
                    if(s<0)Bloom(V(-317,1425,139),143,7);
                    On("SkirtFront");
                    for(int j=0;j<2;j++)
                        Silk(V((63+j*99)*s,850,142),V((122+j*226)*s,563,359-j*54),
                            V((116+j*348)*s,203+j*119,255-j*167),j==0?112:158,leaf,j==0?lichen:rose,vein);
                    On("MantleHem");
                    Quill(V(127*s,812,-274),V(308*s,593,-564),V(433*s,267,-596),X,213,81,bark,leaf,vein);
                    On("Chest");
                }
                On("Fore.L");
                Flute(V(-296,1125,-33),V(-441,1137,57),V(-376,1109,158),52,64,78,bark,leaf,vein);
                On("Hand.L");
                Bloom(V(-413,1208,237),84,5);
                On("Staff");
                Flute(V(408,1318,185),V(747,1409,372),V(617,1803,208),
                    27,44,17,bark,lichen,vein,7);
                Flute(V(399,1377,198),V(195,1558,272),V(334,1752,174),
                    26,38,19,bark,leaf,vein,7);
                for(int i=-1;i<=1;i++)
                {
                    Quill(V(576,1511+104*i,211),V(754,1572+82*i,256),
                        V(809-57*i,1677+115*i,191),Y,61,24,leaf,lichen,vein);
                }
                Bloom(V(625,1834,245),163,7);
                // A curling stem crosses the staff and terminates in a
                // second, half-open whorl below the crown.
                for(int j=0;j<2;j++)
                {
                    int s=j==0?1:-1;
                    Flute(V(408,1142,191),V(426+s*244,1392,355),V(436,1644,231),
                        21,27,13,bark,leaf,lichen);
                    for(int k=0;k<4;k++)
                    {
                        var stem=V(419+104*s,1347+57*k,252);
                        Quill(stem,stem+V(72*s,5,84),stem+V((108+17*k)*s,96,23),Y,42,19,
                            bark,k%2==0?leaf:rose,k%2==0?vein:petal);
                    }
                }
                Bloom(V(329,1713,209),101,5);
                On("Braid");
                Plait(V(-32,1603,-88),V(-184,1248,-362),X,6,36,bark,rose,petal,vein);
                On("Seed");
                Cab(V(457,1748,247),88,107,82,leaf,poison,sap,6);
            }
        }
    }
}
