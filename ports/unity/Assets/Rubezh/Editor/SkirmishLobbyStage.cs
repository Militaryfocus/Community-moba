using System;
using Rubezh.Preview;
using UnityEditor;
using UnityEngine;

namespace Rubezh.EditorTools
{
    // An original, separate three-dimensional lobby stage. There are no
    // hidden in-game blockers, paid art, or references to a third-party lobby.
    public static partial class SkirmishApk
    {
        private static void BuildLobbyStage(SkirmishView view)
        {
            var root=new GameObject("Hall of the Rubezha");
            root.transform.position=new Vector3(200,0,200);
            view.lobbyStage=root;
            var paint=ThreePaint();
            var stone=NewMapMaterial(paint,"LobbyStageStone",null,0,1,0f,.16f);
            var glass=NewMapMaterial(paint,"LobbyStageLantern",null,0,1,0f,.25f);
            glass.SetFloat("_Glow",.65f);
            stone.enableInstancing = glass.enableInstancing = false;
            EditorUtility.SetDirty(stone); EditorUtility.SetDirty(glass);
            Color floor=new Color(.20f,.30f,.35f), slate=new Color(.19f,.27f,.34f),
                rim=new Color(.48f,.51f,.51f), brass=new Color(.64f,.47f,.23f);
            var masonry=new LandscapeMesh();
            var lumina=new LandscapeMesh();

            // Terraced, engraved courtyard and hero plinth, not part of combat.
            Lathe(masonry,Vector3.zero,new[]{-.25f,-.12f,0f},new[]{9.5f,9.5f,9.25f},new[]{slate,floor,rim},64);
            Lathe(masonry,Vector3.zero,new[]{0f,.06f,.13f},new[]{2.1f,2.1f,1.96f},new[]{slate,rim,floor},32);
            Inlay(lumina,Vector3.zero,2.18f,.035f,new Color(.36f,.56f,.62f),32);
            // Ruined towers and colonnade create a lit skyline around the
            // hero. Slate architecture is distinct from the pale battlefield.
            for(int i=0;i<7;i++)
            {
                float x=(i-3)*2.65f;
                var at=new Vector3(x,0,5.7f+.27f*Mathf.Abs(i-3));
                Lathe(masonry,at,new[]{0f,.20f,.45f,3.8f,4.0f,4.23f},
                    new[]{.72f,.72f,.49f,.43f,.64f,.68f},
                    new[]{slate,rim,floor,slate,rim,brass},12);
                Lathe(lumina,at+Vector3.up*4.24f,new[]{0f,.14f,.38f,.46f},
                    new[]{.19f,.26f,.13f,.025f},new[]{brass,new Color(.87f,.56f,.26f),
                    new Color(1f,.77f,.41f),new Color(.98f,.87f,.64f)},8);
            }
            // Stone bridge arches above the colonnade. Each ring sector has
            // bevel color and true depth; gap stays open to the dark skyline.
            for(int i=0;i<6;i++)
            {
                float x=(i-2.5f)*2.65f;
                for(int j=0;j<12;j++)
                {
                    float a=j*Mathf.PI/12f,b=(j+1)*Mathf.PI/12f;
                    Vector3 V(float angle,float r,float z)=>new Vector3(x+Mathf.Cos(angle)*r,3.95f+Mathf.Sin(angle)*r,z);
                    var A=V(a,1.28f,5.8f);var B=V(b,1.28f,5.8f);
                    var C=V(b,1.51f,5.8f);var D=V(a,1.51f,5.8f);
                    masonry.Quad(A,B,C,D,slate,rim);
                    masonry.Quad(A+Vector3.back*.32f,B+Vector3.back*.32f,B,A,floor,rim);
                    masonry.Quad(D,C,C+Vector3.back*.32f,D+Vector3.back*.32f,rim,slate);
                }
            }
            // Original distant bastions silhouetted in graduated blue stone.
            for(int i=0;i<8;i++)
            {
                var at=new Vector3((i-3.5f)*2.65f,-.15f,8.1f+Mathf.Sin(i*.91f));
                float h=4.4f+1.6f*Mathf.Abs(Mathf.Sin(i*2.7f));
                Lathe(masonry,at,new[]{0f,h-.35f,h,h+.20f,h+1.2f},
                    new[]{.92f,.86f,1.02f,.96f,.06f},new[]{slate,new Color(.24f,.32f,.42f),rim,
                        new Color(.22f,.33f,.43f),new Color(.28f,.38f,.47f)},8);
                // Gold windows read as background ambience, not UI.
                for(int k=0;k<2;k++)
                {
                    float y=2.1f+k*1.25f,x=at.x;
                    var a=new Vector3(x-.17f,y,at.z-.92f);var b=new Vector3(x+.17f,y,at.z-.92f);
                    var c=b+Vector3.up*.62f;var d=a+Vector3.up*.62f;
                    lumina.Quad(a,b,c,d,new Color(.57f,.37f,.18f),new Color(.93f,.70f,.39f));
                }
            }
            PersistLandscapeCell(root,"LobbyMasonry",masonry,stone,true);
            PersistLandscapeCell(root,"LobbyLights",lumina,glass,false);
            var lobbyLight=new GameObject("Lobby warm key").AddComponent<Light>();
            lobbyLight.transform.SetParent(root.transform,false);
            lobbyLight.transform.localPosition=new Vector3(-2.2f,3.1f,-3.9f);
            lobbyLight.type=LightType.Point;lobbyLight.range=8f;lobbyLight.intensity=2.2f;
            lobbyLight.color=new Color(1f,.78f,.51f);lobbyLight.shadows=LightShadows.None;
            // Keep the entire stage disabled once a battle or academy starts.
        }
    }
}
