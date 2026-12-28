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
            struct Out { float4 pos : SV_POSITION; half3 ink : TEXCOORD0; };
            float4 _Livery;
            float _Echo;
            Out vert(App v)
            {
                Out o;
                float3 p=v.vertex.xyz;
                half3 rgb=v.ink.rgb;
                float t=_Time.y, w=v.ink.a;
                float phase=2.1*t + p.x*3.1 + p.y*2;
                float echo=saturate(1-(t-_Echo)*1.6);
                if (w < .66)
                {
                    p.z+=w*(.18*sin(phase)+.055*cos(phase*1.6));
                    p.x+=w*(.17+.08*sin(phase*.7)+echo*.22);
                    rgb=lerp(_Livery.rgb,half3(1,.74,.34),saturate((rgb.g-.1)*1.17))*rgb.r;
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
                else rgb=rgb*.83+rgb*rgb.g*.16;
                #ifndef UNITY_COLORSPACE_GAMMA
                    rgb=GammaToLinearSpace(rgb);
                #endif
                o.ink=rgb;
                o.pos=UnityObjectToClipPos(float4(p,1));
                return o;
            }
            fixed4 frag(Out i) : SV_Target { return fixed4(i.ink,1); }
            ENDCG
        }
    }
}
