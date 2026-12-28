Shader "Rubezh/ArenaEdges"
{
    Properties { _MainTex ("Scene",2D)="white"{} }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            half luma(half3 value){return dot(value,half3(.299h,.587h,.114h));}
            half4 frag(v2f_img i):SV_Target
            {
                float2 p=i.uv, stepUV=abs(_MainTex_TexelSize.xy);
                half4 c=tex2D(_MainTex,p);
                half a=luma(tex2D(_MainTex,p-stepUV).rgb);
                half b=luma(tex2D(_MainTex,p+stepUV*float2(1,-1)).rgb);
                half d=luma(tex2D(_MainTex,p+stepUV*float2(-1,1)).rgb);
                half e=luma(tex2D(_MainTex,p+stepUV).rgb);
                half mid=luma(c.rgb);
                half lo=min(mid,min(min(a,b),min(d,e)));
                half hi=max(mid,max(max(a,b),max(d,e)));
                if(hi-lo<max(.045h,.125h*hi))return c;
                float2 along=float2(d+e-a-b,a+d-b-e);
                along=clamp(along/(min(abs(along.x),abs(along.y))+
                    max(.0078,(a+b+d+e)*.03125)),-5.0,5.0)*stepUV;
                half3 closePair=.5h*(tex2D(_MainTex,p-along/6).rgb+tex2D(_MainTex,p+along/6).rgb);
                half3 wide=.5h*closePair+.25h*(tex2D(_MainTex,p-along*.5).rgb+tex2D(_MainTex,p+along*.5).rgb);
                half test=luma(wide);
                return half4((test<lo||test>hi)?closePair:wide,c.a);
            }
            ENDCG
        }
    }
}
