Shader "Rubezh/JadeGround"
{
    Properties { _MainTex ("Painted terrain / spring mask", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert noforwardadd vertex:vert
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        // Global sight map. Keep it out of Properties so a saved material
        // never overrides the current team's vision or the zero strength.
        sampler2D _JadeVisibility;
        float4 _JadeSightUV;
        struct Input { float2 uv_MainTex; float2 sightUV; half4 color : COLOR; half glint; };
        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input,o);
            o.color = v.color;
            float2 p = mul(unity_ObjectToWorld,v.vertex).xz;
            o.sightUV = p * _JadeSightUV.z + _JadeSightUV.xy;
            #ifndef RUBEZH_TERRAIN_LOW
                o.glint = sin(dot(p,float2(2.1,1.5)) + _Time.y*1.4) *
                          cos(dot(p,float2(-1.1,1.2)) + _Time.y*.8);
            #endif
        }
        void surf(Input i, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex,i.uv_MainTex);
            half sight = tex2D(_JadeVisibility,i.sightUV).r;
            half fog = saturate(_JadeSightUV.w)*(1.0h-sight);
            half3 veil = lerp(half3(1,1,1),half3(.64h,.70h,.79h),fog);
            fixed3 ground = c.rgb*i.color.rgb*veil;
            o.Albedo = ground * .43h;
            o.Emission = ground * .49h + half3(.04,.095,.1)*c.a*saturate(i.glint)*veil;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
