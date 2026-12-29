Shader "Rubezh/Sky Pavilion"
{
    Properties
    {
        _Livery ("Court silk", Vector) = (.09,.42,.55,1)
        _Echo ("Last preview", Float) = -100
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct App { float4 vertex : POSITION; float4 ink : COLOR; };
            struct Out { float4 pos : SV_POSITION; half3 ink : TEXCOORD0; half3 weave : TEXCOORD1; };
            half4 _RiftSunTint, _RiftSkyTint;
            float4 _RiftKey;
            float4 _Livery;
            float _Echo, _ArenaQuality;
            Out vert(App v)
            {
                Out o;
                float3 p=v.vertex.xyz;
                half3 rgb=v.ink.rgb;
                float t=_ArenaQuality<.5?0:_Time.y, w=v.ink.a;
                float phase=2.1*t + p.x*3.1 + p.y*2;
                float echo=_ArenaQuality<.5?0:saturate(1-(t-_Echo)*1.6);
                o.weave=half3(0,0,0);
                if (w < .66)
                {
                    p.z+=w*(.18*sin(phase)+.055*cos(phase*1.6));
                    p.x+=w*(.17+.08*sin(phase*.7)+echo*.22);
                    o.weave=half3(v.ink.g,v.ink.b,v.ink.r);
                    half fold=.5+.5*cos(phase+.4);
                    rgb=_Livery.rgb*v.ink.r*lerp(_RiftSkyTint.rgb*1.35h,_RiftSunTint.rgb,fold);
                    rgb+=_RiftSkyTint.rgb*(.056h*fold*fold);
                }
                else if (w < .8)
                {
                    p.x+=.12*sin(phase);
                    p.y+=.21*sin(.83*t+p.z*22);
                    rgb*=.86+.25*sin(phase*2)+echo;
                }
                else if (w < .94)
                {
                    rgb=lerp(rgb*_Livery.rgb*1.8,rgb,.46+.24*sin(phase));
                    rgb+=echo*.63;
                }
                else if(w < .982)
                {
                    float angle=t*.073+echo*echo*.24;
                    float2 d=p.xy-float2(0,1.53);
                    float u=cos(angle),v0=sin(angle);
                    p.xy=float2(u*d.x-v0*d.y,u*d.y+v0*d.x)+float2(0,1.53);
                    half flash=pow(saturate(1-abs(p.x+.53*p.y-.61)),6);
                    rgb=lerp(rgb*_RiftSkyTint.rgb,rgb,.44+.32*flash)+.32*echo*_Livery.rgb;
                }
                else
                {
                    half exposure=saturate(.51+.28*dot(p.xz,_RiftKey.xz)+.07*p.y);
                    half3 enamel=lerp(_RiftSkyTint.rgb*1.23h,_RiftSunTint.rgb,exposure);
                    rgb*=enamel*(.83h+.16h*rgb.g);
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                    rgb=GammaToLinearSpace(rgb);
                #endif
                o.ink=rgb;
                o.pos=UnityObjectToClipPos(float4(p,1));
                return o;
            }
            // The thread pattern follows the cloth even at full zoom.
            fixed4 frag(Out i) : SV_Target
            {
                if(i.weave.z<.1) return fixed4(i.ink,1);
                half x=abs(i.weave.x-.5), y=i.weave.y;
                half v=abs(y-.366)*2.85;
                half lozenge=x+v;
                half wing=abs(v-.48*x-.025);
                half rays=1-smoothstep(.011,.026,wing);
                rays*=smoothstep(.15,.23,x)*(1-smoothstep(.31,.38,x));
                half gem=1-smoothstep(.084,.107,x*1.35+v*.65);
                half wire=1-smoothstep(.009,.025,min(abs(lozenge-.27),abs(lozenge-.32)));
                half rim=min(.5-x,min(y,1-y)*2.85);
                half braid=1-smoothstep(.009,.024,min(abs(rim-.036),abs(rim-.082)));
                half tip=1-smoothstep(.002,.007,abs(y-.81+.32*x));
                half stitch=max(max(gem,wire),max(rays,max(braid,tip*(1-smoothstep(.32,.43,x)))));
                half3 gold=half3(1,.77,.37)*(.56+.72*i.weave.z)*lerp(_RiftSunTint.rgb,half3(1,1,1),.54h);
                #ifndef UNITY_COLORSPACE_GAMMA
                    gold=GammaToLinearSpace(gold);
                #endif
                return fixed4(lerp(i.ink,gold,stitch),1);
            }
            ENDCG
        }
    }
}
