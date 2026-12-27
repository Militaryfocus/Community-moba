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
        struct Input { float2 uv_MainTex; half4 color : COLOR; half glint; };
        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input,o);
            #ifndef RUBEZH_TERRAIN_LOW
                float2 p = v.vertex.xz;
                o.glint = sin(dot(p,float2(2.1,1.5)) + _Time.y*1.4) *
                          cos(dot(p,float2(-1.1,1.2)) + _Time.y*.8);
            #endif
        }
        void surf(Input i, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex,i.uv_MainTex);
            fixed3 ground = c.rgb*i.color.rgb;
            o.Albedo = ground * .43h;
            o.Emission = ground * .49h + half3(.04,.095,.1)*c.a*saturate(i.glint);
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
