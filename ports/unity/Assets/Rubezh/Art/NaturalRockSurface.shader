Shader "Rubezh/NaturalRockSurface"
{
    Properties
    {
        _MainTex("Photographic rock albedo",2D)="white"{}
        _NormalMap("Photographic rock normal",2D)="bump"{}
        _ORM("Roughness (linear)",2D)="white"{}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Back
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        struct Input { float2 uv_MainTex; };
        sampler2D _MainTex,_NormalMap,_ORM;
        void surf(Input i,inout SurfaceOutputStandard o)
        {
            o.Albedo=tex2D(_MainTex,i.uv_MainTex).rgb;
            #if defined(RUBEZH_TERRAIN_LOW)
            o.Normal=half3(0,0,1);o.Smoothness=.12;
            #else
            half3 n=UnpackNormal(tex2D(_NormalMap,i.uv_MainTex));
            o.Normal=normalize(half3(n.xy*.65,n.z));
            o.Smoothness=saturate(1-tex2D(_ORM,i.uv_MainTex).g);
            #endif
            o.Metallic=0;o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
