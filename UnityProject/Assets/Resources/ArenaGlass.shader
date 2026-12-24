Shader "IceLab/ArenaGlass" {
 Properties { _Color("Tint", Color)=(.62,.82,.93,.13) }
 SubShader {
   Tags { "Queue"="Transparent" "RenderType"="Transparent" }
   Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Off
   Pass {
     CGPROGRAM
     #pragma vertex vert
     #pragma fragment frag
     #include "UnityCG.cginc"
     fixed4 _Color;
     struct appdata{float4 vertex:POSITION;float3 normal:NORMAL;};
     struct v2f {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 n:TEXCOORD1;};
     v2f vert(appdata v){v2f o;o.pos=UnityObjectToClipPos(v.vertex);o.world=mul(unity_ObjectToWorld,v.vertex).xyz;o.n=UnityObjectToWorldNormal(v.normal);return o;}
     fixed4 frag(v2f i):SV_Target{
        float edge=pow(1-abs(dot(normalize(i.n),normalize(_WorldSpaceCameraPos.xyz-i.world))),3);
        return fixed4(_Color.rgb+edge*.10,_Color.a+edge*.16);
     }
     ENDCG
   }
 }
 Fallback Off
}
