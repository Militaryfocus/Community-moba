Shader "Rubezh/LivingCourt"
{
    Properties
    {
        _MainTex("Court",2D)="black"{}
        _Venue("Location",Float)=0
    }
    SubShader
    {
        Tags { "Queue"="Geometry+350" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile __ RUBEZH_TERRAIN_LOW
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Venue;
            struct Varyings { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; };
            Varyings vert(appdata_base v)
            {
                Varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.uv=v.texcoord.xy;
                return o;
            }
            half4 frag(Varyings i):SV_Target
            {
                float2 uv=i.uv;
                half3 paint=tex2D(_MainTex,uv).rgb;
                #ifndef RUBEZH_TERRAIN_LOW
                    // Preserve architecture. Drift only the light on clouds
                    // and reflected water, never the source coordinates.
                    float t=_Time.y;
                    half luminance=dot(paint,half3(.24,.62,.14));
                    half light=saturate(luminance*3.1h);
                    half upper=smoothstep(.35,.8,uv.y);
                    half weave=.5+.5*sin(16*uv.x+5*uv.y-t*.29+1.6*sin(uv.y*13+t*.23));
                    half tide=.5+.5*sin(uv.y*235-t*2+sin(uv.x*38+t*.54));
                    half cool=saturate((paint.b+paint.g-2*paint.r)*3.1);
                    half forge=saturate(_Venue-2);
                    half flame=saturate((paint.r-paint.b)*2.1)*forge;
                    half lunar=saturate(1-abs(_Venue-1));
                    half lotus=saturate(1-abs(_Venue-2));
                    half3 gleam=lerp(half3(1,.74,.36),half3(.23,.58,1),lunar);
                    gleam=lerp(gleam,half3(.35,.97,.69),lotus);
                    paint+=gleam*(upper*weave*weave*light*.058);
                    paint+=half3(.38,.74,.89)*tide*tide*cool*light*(1-upper)*.067;
                    paint+=half3(1,.38,.085)*flame*(.044+.024*sin(t*4+uv.x*15)+.018*weave);
                    float2 sky=uv*float2(81,42);
                    float2 cell=floor(sky);
                    float id=frac(dot(frac(cell*float2(.157,.941)),float2(17.314,8.793)));
                    float2 center=.18+.64*frac(float2(31.3,19.1)*id);
                    float2 d=frac(sky)-center;
                    half star=saturate(1-150*dot(d,d))*step(.82,id)*upper*lunar;
                    paint+=gleam*star*(.38+.29*sin(t*1.72+id*180));
                #endif
                return half4(paint,1);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}
