using System.Collections.Generic;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private sealed partial class Regalia
        {
            // Record the moving vertices while they are being cut. The model
            // may be reindexed by Unity later. Do not locate features from
            // texture colour or rely on the indices of an imported GLB.
            private readonly List<(int vertex,Vector3 lid,Vector3 eye,Vector3 lift)> expression=new List<(int,Vector3,Vector3,Vector3)>();

            private void CutLids(int start,int pupil,int brow,int s,Vector3 origin,float size,bool dark)
            {
                for(int j=start;j<start+44;j++)
                {
                    bool lining=j<start+22,upper=(j-start)%2==0;
                    float t=((j-start)%22/2)*.1f;
                    float curve=Mathf.Sin(t*Mathf.PI);
                    float slope=(t-.5f)*(dark?17f:8f);
                    float crease=slope-4f*curve+(upper?1.5f:-1.5f);
                    // Outer shadow strips stretch over the eye as the two
                    // edges meet. The ivory and cornea retract under them.
                    float y=origin.y+crease*size-pos[j].y*1000f;
                    float cover=size<=.61f?6f:2f;
                    var fold=V(0,y,(lining?cover:-7f)*size);
                    var arch=Y*(curve*size*(upper?3.5f:1f));
                    expression.Add((j,fold,Vector3.zero,arch));
                    if(lining)
                    {
                        int seam=start+44+(upper?0:22)+(j-start)/2*2;
                        expression.Add((seam,fold,Vector3.zero,arch));
                        // Unroll the upper lid over the underlying painted
                        // socket of the three older, smaller heads.
                        if(size<=.61f)
                        {
                            float hinge=upper?22f:18f;
                            expression.Add((seam+1,Z*(hinge*size*curve),Vector3.zero,Vector3.zero));
                        }
                    }
                }
                for(int j=pupil;j<brow;j++)
                {
                    var eye=pos[j]*1000f-origin;
                    var fold=V(0,-.8f*eye.y-size*4f,-18f*size);
                    expression.Add((j,fold,V(6,s,-1.7f*s)*size,Y*size));
                }
                for(int j=brow;j<pos.Count;j++)
                {
                    float t=Mathf.Clamp01((pos[j].x*1000f*s-origin.x*s+35f)/87f);
                    expression.Add((j,Y*(-2f*size),Vector3.zero,Y*((s<0?6f:10f)*(1f-t))));
                }
            }

            private void CutSmile(int start,float width)
            {
                for(int i=start;i<pos.Count;i++)
                {
                    float v=Mathf.Clamp01(Mathf.Abs(pos[i].x)*1000f/width);
                    expression.Add((i,Vector3.zero,Vector3.zero,
                        V(pos[i].x*73f,v*v*6f-.65f,1.2f*v)));
                }
            }

            private void SetExpression(Mesh mesh)
            {
                if(expression.Count==0)return;
                if(expression.Count>512)throw new BuildFailedException("Expression vertex budget "+mesh.name);
                // One temporary import buffer. Only affected vertices are
                // stored by AddBlendShapeFrame. No vertex uploads at runtime.
                var deltas=new Vector3[pos.Count];
                void Write(string name,int index)
                {
                    bool active=false;
                    foreach(var part in expression)
                    {
                        Vector3 offset=index switch
                        {
                            0=>part.lid, 1=>part.eye, 2=>part.eye*(-1f), _=>part.lift
                        };
                        deltas[part.vertex]=offset*.001f;
                        active|=offset.sqrMagnitude>.0001f;
                    }
                    if(active)mesh.AddBlendShapeFrame(name,100f,deltas,null,null);
                }
                Write("CourtLids",0);
                Write("CourtRight",1);
                Write("CourtLeft",2);
                Write("CourtLift",3);
            }

            private void Visor(string id)
            {
                bool stone=id=="granit";
                On(stone?"Head":"head");
                for(int s=-1;s<=1;s+=2)
                {
                    // A travelling highlight rather than a human eye on
                    // the closed helms. It retracts into the faceplate.
                    var center=stone?V(58*s,1568,152):V(59*s,1789,174);
                    var axis=stone?V(s,.31f,-.5f):V(s,.36f,-.38f);
                    int start=pos.Count;
                    Quill(center-axis*29,center+Z*6,center+axis*37,Y,
                        5,4,azure,frost,ice);
                    Gem(center+Z*5,6,9,6,azure,frost,pearl);
                    for(int j=start;j<pos.Count;j++)
                        expression.Add((j,Z*(-25f),axis*(s*12f),Z*3f));
                }
            }
        }
    }
}
