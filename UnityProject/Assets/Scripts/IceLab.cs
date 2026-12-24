using UnityEngine;
using UnityEngine.Rendering;

public sealed class IceLab : MonoBehaviour
{
    private Rigidbody puck;
    public Rigidbody Puck => puck;
    public Camera View => view;
    public void HidePractice(){if(skaterModel!=null){Destroy(skaterModel);skaterModel=null;}if(goalieModel!=null){Destroy(goalieModel);goalieModel=null;}}
    public Material ColorMaterial(Color c)=>Mat(c);
    public void PracticeCamera(){view.transform.position=new Vector3(0,9.7f,-2.9f);view.transform.LookAt(new Vector3(0,0,21f));view.fieldOfView=50;}
    private ClubManager manager;
    private GameObject skaterModel, goalieModel;
    private BoxCollider goalieBlock;
    private readonly System.Collections.Generic.Dictionary<string,Material> kitMaterials=new System.Collections.Generic.Dictionary<string,Material>();
    public int Goals => goals;
    public void ConfigureClub(ClubManager.Team home, ClubManager.Team away) {
        HidePractice(); PracticeCamera();
        skaterModel=PlayerModel("skater",home,"home",new Vector3(-1.4f,0,13.0f),0);
        goalieModel=PlayerModel("goalie",away,"away",new Vector3(0,0,25.7f),180);
        if(goalieModel!=null) {
            goalieBlock=goalieModel.AddComponent<BoxCollider>(); goalieBlock.center=new Vector3(0,.48f,0); goalieBlock.size=new Vector3(.54f,1.05f,.42f); goalieBlock.sharedMaterial=bumper;
        }
        ResetPuck();
    }
    public GameObject PlayerModel(string asset,ClubManager.Team t,string variant,Vector3 position,float yaw) {
        var source=Resources.Load<GameObject>("KHL/"+asset); if(source==null)return null;
        var parent=new GameObject(asset+" "+t.name);
        var obj=Instantiate(source,parent.transform);
        var renderers=obj.GetComponentsInChildren<Renderer>();
        if(renderers.Length==0){Destroy(parent);return null;}
        Bounds bounds=renderers[0].bounds; foreach(var r in renderers)bounds.Encapsulate(r.bounds);
        if(bounds.size.y>.001f){float scale=1.85f/bounds.size.y;obj.transform.localScale=Vector3.one*scale;obj.transform.localPosition=-new Vector3(bounds.center.x,bounds.min.y,bounds.center.z)*scale;}
        Color main; ColorUtility.TryParseHtmlString(variant=="home"?t.homeColor:t.awayColor,out main);
        Color accent; ColorUtility.TryParseHtmlString(t.accent,out accent);
        Texture2D atlas=Resources.Load<Texture2D>("KHL/"+t.id+"_"+variant+"_atlas");
        foreach(var rr in renderers){if(rr is SkinnedMeshRenderer skin)skin.updateWhenOffscreen=true;var mats=rr.sharedMaterials;
            for(int i=0;i<mats.Length;i++){var orig=mats[i];string n=orig==null?"":orig.name;Color c=orig!=null&&orig.HasProperty("_Color")?orig.color:new Color(.1f,.14f,.19f);
                bool torso=n.IndexOf("UniformBody",System.StringComparison.OrdinalIgnoreCase)>=0;
                if(torso)c=Color.white;
                else if(n.Contains("Uniform")||n.Contains("Helmet"))c=main;
                else if(n.Contains("Accent"))c=accent;
                string key=t.id+"_"+variant+"_"+n;
                if(!kitMaterials.TryGetValue(key,out Material m)){
                    m=Mat(c,.32f);if(torso&&atlas!=null)m.SetTexture("_MainTex",atlas);
                    bool fabric=n.Contains("Uniform")||n.Contains("Accent");
                    bool equipment=n.Contains("Equipment")||n.Contains("Helmet")||n.Contains("Pad");
                    if(fabric||equipment){string k=fabric?"fabric":"equipment";var nm=Resources.Load<Texture2D>("KHL/"+k+"_normal");var rm=Resources.Load<Texture2D>("KHL/"+k+"_rough");if(nm!=null)m.SetTexture("_BumpMap",nm);if(rm!=null){m.SetTexture("_RoughTex",rm);m.SetFloat("_UseRoughness",1);}m.SetTextureScale("_BumpMap",Vector2.one*3);m.SetTextureScale("_RoughTex",Vector2.one*3);}
                    kitMaterials[key]=m;
                }
                mats[i]=m;
            }rr.sharedMaterials=mats;
        }
        parent.transform.position=position;parent.transform.rotation=Quaternion.Euler(0,yaw,0);return parent;
    }
    private Camera view;
    private Material ice, white, blue, red, yellow, steel, black, crowd, dark;
    private Vector2 pointer;
    private float prevZ;
    private bool dragging, scored;
    private int goals, shots;
    private string status = "DRAG toward the goal to shoot";
    public const float goalZ = 26.65f;
    private static readonly Vector3 start = new Vector3(0, .08f, 14.0f);
    private PhysicsMaterial sliding, bumper;

    private Material Mat(Color color, float smoothness = .3f)
    {
        Shader shader = Resources.Load<Shader>("IceLabSurface");
        if (shader == null) shader = Shader.Find("Standard");
        var m = new Material(shader);
        m.color = color;
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
        return m;
    }
    private GameObject Shape(PrimitiveType p, string name, Vector3 pos, Vector3 scale, Material mat, bool collider)
    {
        var obj = GameObject.CreatePrimitive(p);
        obj.name = name; obj.transform.SetParent(transform);
        obj.transform.position = pos; obj.transform.localScale = scale;
        obj.GetComponent<Renderer>().sharedMaterial = mat;
        var c = obj.GetComponent<Collider>();
        if (c != null && !collider) { c.enabled = false; Destroy(c); }
        else if (c != null && bumper != null) c.sharedMaterial = bumper;
        return obj;
    }
    private GameObject Box(string n, Vector3 pos, Vector3 scale, Material m, bool col = false)
        => Shape(PrimitiveType.Cube, n, pos, scale, m, col);
    private void Line(Vector3 a, Vector3 b, float width, Material mat)
    {
        var o = Shape(PrimitiveType.Cube, "Ice marking", (a+b)*.5f, new Vector3(width,.005f, Vector3.Distance(a,b)), mat, false);
        o.transform.rotation = Quaternion.LookRotation(b-a, Vector3.up);
    }
    private void Tube(Vector3 a, Vector3 b, float radius, Material mat, bool col=false)
    {
        var o = Shape(PrimitiveType.Cylinder, "Tube", (a+b)*.5f, new Vector3(radius*2,Vector3.Distance(a,b)*.5f,radius*2), mat, false);
        o.transform.rotation = Quaternion.FromToRotation(Vector3.up, b-a);
        if (col) { var box=o.AddComponent<BoxCollider>(); box.size=Vector3.one; box.sharedMaterial=bumper; }
    }
    private void Ring(float x, float z, float radius, Material mat)
    {
        const int n=56;
        for(int i=0;i<n;i++){
            float a=2*Mathf.PI*i/n,b=2*Mathf.PI*(i+1)/n;
            Line(new Vector3(x+radius*Mathf.Cos(a),.012f,z+radius*Mathf.Sin(a)),new Vector3(x+radius*Mathf.Cos(b),.012f,z+radius*Mathf.Sin(b)),.045f,mat);
        }
    }
    // Original arena mesh authored and batched in Blender; keep physics geometry independent.
    bool BuildArena(){
        var prefab=Resources.Load<GameObject>("KHL/arena_bowl_v4");if(prefab==null)return false;
        try{
            var arena=Instantiate(prefab,transform);arena.name="Arena V4 • Blender bowl";
            var rr=arena.GetComponentsInChildren<Renderer>();if(rr.Length==0){Destroy(arena);return false;}
            Bounds b=rr[0].bounds;foreach(var r in rr)b.Encapsulate(r.bounds);
            if(b.size.x>b.size.z){arena.transform.Rotate(0,90,0);b=rr[0].bounds;foreach(var r in rr)b.Encapsulate(r.bounds);}
            float factor=84.75f/Mathf.Max(1,b.size.z);if(Mathf.Abs(factor-1)<.035f)factor=1;arena.transform.localScale*=factor;
            b=rr[0].bounds;foreach(var r in rr)b.Encapsulate(r.bounds);
            arena.transform.position-=new Vector3(b.center.x,b.min.y,b.center.z);
            var palette=new System.Collections.Generic.Dictionary<string,Color>{
                {"Concrete",new Color(.21f,.24f,.30f)},{"TierEdge",new Color(.44f,.48f,.55f)},{"SeatMarine",new Color(.048f,.13f,.25f)},
                {"SeatIce",new Color(.12f,.34f,.49f)},{"SeatRed",new Color(.48f,.05f,.085f)},{"SeatSteel",new Color(.25f,.32f,.39f)},
                {"Rail",new Color(.45f,.51f,.59f)},{"Wall",new Color(.055f,.075f,.12f)},{"Fascia",new Color(.06f,.20f,.35f)},
                {"LightPanel",new Color(.77f,.92f,1f)},{"CrowdNavy",new Color(.09f,.14f,.22f)},{"CrowdBlue",new Color(.15f,.33f,.55f)},
                {"CrowdRed",new Color(.63f,.13f,.17f)},{"CrowdWhite",new Color(.68f,.73f,.79f)},{"CrowdGrey",new Color(.31f,.35f,.40f)},
                {"CrowdGold",new Color(.62f,.42f,.15f)},{"SkinWarm",new Color(.63f,.43f,.28f)},{"SkinLight",new Color(.78f,.60f,.44f)},
                {"Hair",new Color(.12f,.07f,.045f)},{"Black",new Color(.025f,.03f,.045f)},{"BoardWhite",new Color(.86f,.90f,.94f)},{"BoardRed",new Color(.60f,.025f,.045f)},{"BoardYellow",new Color(.95f,.70f,.08f)}
            };
            var mats=new System.Collections.Generic.Dictionary<string,Material>();
            foreach(var r in rr){
                var old=r.sharedMaterials;
                for(int i=0;i<old.Length;i++){
                    string n=old[i]==null?r.name:old[i].name;
                    if(!mats.TryGetValue(n,out var mat)){
                        if(n.Contains("RinkIce"))mat=ice;
                        else if(n.Contains("Glass")){
                            var shader=Resources.Load<Shader>("ArenaGlass");
                            if(shader!=null){mat=new Material(shader);mat.color=new Color(.62f,.83f,.95f,.095f);}
                            else mat=Mat(new Color(.55f,.72f,.82f));
                        }else{
                            Color col;bool known=palette.TryGetValue(n,out col);
                            if(!known)foreach(var pair in palette)if(n.StartsWith(pair.Key)){col=pair.Value;known=true;break;}
                            if(!known)col=new Color(.19f,.24f,.31f);
                            mat=Mat(col,n.Contains("Rail")?.55f:.22f);
                        }
                        mats[n]=mat;
                    }
                    old[i]=mat;
                }
                r.sharedMaterials=old;r.shadowCastingMode=ShadowCastingMode.Off;
            }
            Debug.Log("ARENA V4 BLENDER BOWL READY: "+rr.Length+" grouped renderers; "+b.size.ToString());return true;
        }catch(System.Exception ex){Debug.LogWarning("Arena V4 fallback: "+ex.Message);return false;}
    }
    private void Awake()
    {
        Application.targetFrameRate=60;
        QualitySettings.antiAliasing=2;
        QualitySettings.shadowDistance=62; QualitySettings.shadows=ShadowQuality.All;
        Physics.gravity=new Vector3(0,-9.81f,0);
        sliding=new PhysicsMaterial("Ice") { dynamicFriction=.015f,staticFriction=.02f,bounciness=.02f,frictionCombine=PhysicsMaterialCombine.Minimum };
        bumper=new PhysicsMaterial("Board") { dynamicFriction=.015f,staticFriction=.02f,bounciness=.68f,bounceCombine=PhysicsMaterialCombine.Maximum,frictionCombine=PhysicsMaterialCombine.Minimum };
        ice=Mat(new Color(.73f,.82f,.89f),.76f);
        var iceMap=Resources.Load<Texture2D>("KHL/ice_surface_v4");if(iceMap!=null){ice.SetTexture("_MainTex",iceMap);ice.SetTextureScale("_MainTex",new Vector2(4,7));} white=Mat(new Color(.88f,.92f,.94f)); blue=Mat(new Color(.035f,.19f,.52f));
        red=Mat(new Color(.66f,.031f,.045f),.55f); yellow=Mat(new Color(.95f,.7f,.1f)); steel=Mat(new Color(.53f,.65f,.72f),.78f);
        black=Mat(new Color(.025f,.028f,.034f)); crowd=Mat(new Color(.17f,.26f,.35f)); dark=Mat(new Color(.055f,.08f,.11f));
        RenderSettings.ambientMode=AmbientMode.Flat; RenderSettings.ambientLight=new Color(.39f,.44f,.53f);
        RenderSettings.fog=true; RenderSettings.fogColor=new Color(.10f,.15f,.21f); RenderSettings.fogMode=FogMode.Linear; RenderSettings.fogStartDistance=57; RenderSettings.fogEndDistance=115;
        var sun=new GameObject("Arena key light").AddComponent<Light>(); sun.type=LightType.Directional; sun.color=new Color(.92f,.94f,1); sun.intensity=.92f; sun.shadows=LightShadows.Soft; sun.transform.rotation=Quaternion.Euler(52,-26,0);
        var fill=new GameObject("Arena fill").AddComponent<Light>(); fill.type=LightType.Directional; fill.intensity=.36f; fill.color=new Color(.72f,.85f,1f); fill.transform.rotation=Quaternion.Euler(40,148,0);
        view=new GameObject("Main Camera").AddComponent<Camera>(); view.gameObject.tag="MainCamera"; view.clearFlags=CameraClearFlags.SolidColor; view.backgroundColor=new Color(.045f,.074f,.12f); view.fieldOfView=50; view.nearClipPlane=.12f; view.farClipPlane=125;
        view.transform.position=new Vector3(0,9.7f,-7.9f); view.transform.LookAt(new Vector3(0,0,15.5f));
        var rinkSurface=Box("Ice surface",new Vector3(0,-.18f,0),new Vector3(26,.36f,60),ice,true);
        var rinkCol=rinkSurface.GetComponent<Collider>();if(rinkCol!=null)rinkCol.sharedMaterial=sliding;
        bool detailedArena=BuildArena();if(detailedArena)rinkSurface.GetComponent<Renderer>().enabled=false;
        for(int s=-1;s<=1;s+=2){
          if(!detailedArena){
          Box("Side board",new Vector3(s*13.08f,.57f,0),new Vector3(.18f,1.14f,60),white,true);
          Box("Side kickplate",new Vector3(s*12.97f,.12f,0),new Vector3(.04f,.24f,60),yellow);
          Box("Side cap",new Vector3(s*13.08f,1.18f,0),new Vector3(.24f,.08f,60),red);
          Box("End board",new Vector3(0,.57f,s*30.08f),new Vector3(26.1f,1.14f,.18f),white,true);
          Box("End kickplate",new Vector3(0,.12f,s*29.97f),new Vector3(26,.24f,.04f),yellow);
          Box("End cap",new Vector3(0,1.18f,s*30.08f),new Vector3(26.25f,.08f,.24f),red);
          }
          if(!detailedArena)for(int i=0;i<5;i++){
            Box("Stand tier",new Vector3(s*(14.7f+i*1.08f),.43f+i*.59f,0),new Vector3(1.05f,.83f,61.0f),i%2==0?crowd:dark);
          }
          if(!detailedArena)for(int i=0;i<31;i++) Box("Glass bracket",new Vector3(s*13.08f,1.84f,-30+i*2),new Vector3(.065f,1.35f,.065f),steel);
          Line(new Vector3(-13,.012f,s*7.5f),new Vector3(13,.012f,s*7.5f),.20f,blue);
          // Neutral face-off dots and the main end-zone dots.
          for(int sign=-1;sign<=1;sign+=2){
            Shape(PrimitiveType.Cylinder,"Neutral zone dot",new Vector3(sign*6.2f,.019f,s*6f),new Vector3(.30f,.003f,.30f),red,false);
            Shape(PrimitiveType.Cylinder,"End zone dot",new Vector3(sign*6.2f,.019f,s*20f),new Vector3(.42f,.003f,.42f),red,false);
            float cx=sign*6.2f,cz=s*20f;for(int hz=-1;hz<=1;hz+=2){
              Line(new Vector3(cx-.8f,.016f,cz+hz*1.0f),new Vector3(cx-.25f,.016f,cz+hz*1.0f),.06f,red);
              Line(new Vector3(cx+.25f,.016f,cz+hz*1.0f),new Vector3(cx+.8f,.016f,cz+hz*1.0f),.06f,red);
            }
          }
          // Transparent panels in Blender are visual; separate colliders stop lifted pucks.
          if(!detailedArena){var gs=new GameObject("Side glass collider");gs.transform.SetParent(transform);gs.transform.position=new Vector3(s*13.10f,2.02f,0);var sc=gs.AddComponent<BoxCollider>();sc.size=new Vector3(.065f,1.75f,60);sc.sharedMaterial=bumper;
          var ge=new GameObject("End glass collider");ge.transform.SetParent(transform);ge.transform.position=new Vector3(0,2.02f,s*30.10f);var ec=ge.AddComponent<BoxCollider>();ec.size=new Vector3(26,1.75f,.065f);ec.sharedMaterial=bumper;}
          float goalLineHalf=detailedArena?6+Mathf.Sqrt(49-Mathf.Pow(goalZ-23,2)):13;Line(new Vector3(-goalLineHalf,.012f,s*goalZ),new Vector3(goalLineHalf,.012f,s*goalZ),.055f,red);
          for(int x=-1;x<=1;x+=2) Ring(x*6.2f,s*20.0f,3.7f,red);
        }
        Line(new Vector3(-13,.012f,0),new Vector3(13,.012f,0),.12f,red); Ring(0,0,4.1f,blue);
        if(detailedArena)BuildRoundedRinkCollisions();
        Shape(PrimitiveType.Cylinder,"Centre dot",new Vector3(0,.019f,0),new Vector3(.32f,.003f,.32f),blue,false);
        BuildNet(1); BuildNet(-1);
        var p=Shape(PrimitiveType.Cylinder,"Puck",start,new Vector3(.0762f,.0127f,.0762f),black,false);
        var mesh=p.AddComponent<MeshCollider>(); mesh.sharedMesh=p.GetComponent<MeshFilter>().sharedMesh; mesh.convex=true; mesh.sharedMaterial=sliding;
        puck=p.AddComponent<Rigidbody>(); puck.mass=.165f; puck.linearDamping=.035f; puck.angularDamping=.09f; puck.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic; puck.interpolation=RigidbodyInterpolation.Interpolate; puck.constraints=RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        prevZ=start.z;
        manager=gameObject.AddComponent<ClubManager>();manager.Init(this);
    }
    void BuildRoundedRinkCollisions(){
        var points=new System.Collections.Generic.List<Vector3>(52);
        int[,] signs={{1,1},{-1,1},{-1,-1},{1,-1}};
        for(int c=0;c<4;c++)for(int i=0;i<=12;i++){
            float t=i*Mathf.PI/24f;int sx=signs[c,0],sz=signs[c,1];
            float x=sx*(6+7*(sx==sz?Mathf.Cos(t):Mathf.Sin(t))),z=sz*(23+7*(sx==sz?Mathf.Sin(t):Mathf.Cos(t)));
            points.Add(new Vector3(x,0,z));
        }
        for(int i=0;i<points.Count;i++){
            Vector3 a=points[i],b=points[(i+1)%points.Count],d=b-a;
            var wall=new GameObject("Rounded rink board/glass collider");wall.transform.SetParent(transform);
            wall.transform.position=(a+b)*.5f+Vector3.up*1.44f;
            wall.transform.rotation=Quaternion.LookRotation(d);
            var c=wall.AddComponent<BoxCollider>();c.size=new Vector3(.18f,2.88f,d.magnitude+.025f);c.sharedMaterial=bumper;
        }
    }
    private void BuildNet(int dir){
        float z=goalZ*dir;
        var crease=Shape(PrimitiveType.Cylinder,"Goal crease",new Vector3(0,.016f,z-dir*.64f),new Vector3(2.7f,.005f,2.2f),Mat(new Color(.34f,.59f,.82f),.7f),false);
        const float half=.915f, top=1.22f, rear=1.02f, r=.045f;
        Tube(new Vector3(-half,0,z),new Vector3(-half,top,z),r,red,true);
        Tube(new Vector3(half,0,z),new Vector3(half,top,z),r,red,true);
        Tube(new Vector3(-half,top,z),new Vector3(half,top,z),r,red,true);
        for(int s=-1;s<=1;s+=2){
          Tube(new Vector3(s*half,.04f,z),new Vector3(s*half,.04f,z+dir*rear),r,red,true);
          Tube(new Vector3(s*half,top,z),new Vector3(s*half,.04f,z+dir*rear),.026f,steel);
        }
        Tube(new Vector3(-half,.04f,z+dir*rear),new Vector3(half,.04f,z+dir*rear),r,red,true);
        var back=new GameObject("Net back collision");back.transform.SetParent(transform);back.transform.position=new Vector3(0,.46f,z+dir*rear*.80f);
        var netCollider=back.AddComponent<BoxCollider>();netCollider.size=new Vector3(1.78f,.90f,.045f);
        netCollider.sharedMaterial=new PhysicsMaterial("Net damping"){dynamicFriction=.6f,staticFriction=.6f,bounciness=.04f};
        for(int i=0;i<=16;i++){
          float x=-half+2*half*i/16;
          Tube(new Vector3(x,top,z),new Vector3(x,.065f,z+dir*rear),.006f,white);
        }
        for(int i=0;i<=12;i++){
          float t=i/12f;
          Tube(new Vector3(-half,Mathf.Lerp(top,.065f,t),Mathf.Lerp(z,z+dir*rear,t)),new Vector3(half,Mathf.Lerp(top,.065f,t),Mathf.Lerp(z,z+dir*rear,t)),.006f,white);
          foreach(int s in new[]{-1,1}) Tube(new Vector3(s*half,Mathf.Lerp(top,.065f,t),Mathf.Lerp(z,z+dir*rear,t)),new Vector3(s*half,.065f,Mathf.Lerp(z,z+dir*rear,t)),.006f,white);
        }
    }
    private void Update()
    {
        if(manager!=null&&!manager.Practice){dragging=false;return;}
        if(goalieModel!=null){var posG=goalieModel.transform.position;posG.x=Mathf.Sin(Time.time*1.55f)*.63f;goalieModel.transform.position=posG;}
        bool begin=Input.GetMouseButtonDown(0), end=Input.GetMouseButtonUp(0);
        Vector2 pos=Input.mousePosition;
        if(Input.touchCount>0){
            Touch t=Input.GetTouch(0); pos=t.position; begin=t.phase==TouchPhase.Began; end=t.phase==TouchPhase.Ended; if(t.phase==TouchPhase.Canceled){ dragging=false; return; }
        }
        if(begin){ dragging=pos.y>Screen.height*.20f && pos.y<Screen.height*.86f; pointer=pos; }
        if(end && dragging){ dragging=false; Vector2 swipe=pos-pointer; if(swipe.magnitude<12) Shoot(pos); else Shoot(new Vector2(Screen.width*.5f+swipe.x*1.1f, Screen.height*.72f+swipe.y*.25f)); }
        if(Input.GetKeyDown(KeyCode.R)) ResetPuck();
        if(Input.GetKeyDown(KeyCode.Space)) Shoot(new Vector2(Screen.width*.5f,Screen.height*.65f));
    }
    private void Shoot(Vector2 screen)
    {
        if(scored || puck.linearVelocity.sqrMagnitude>1.5f) return;
        Ray ray=view.ScreenPointToRay(screen);
        Plane plane=new Plane(Vector3.up,Vector3.zero);
        Vector3 target=new Vector3(0,0,goalZ);
        if(plane.Raycast(ray,out float distance)){
          Vector3 hit=ray.GetPoint(distance);
          // Map a gesture to the goal mouth: center shots stay straight, edge taps aim wide.
          target.x=Mathf.Clamp(hit.x*.42f,-4,4);
        }
        Vector3 direction=target-puck.position; direction.y=0;
        puck.linearVelocity=direction.normalized*22f; puck.angularVelocity=new Vector3(0,12,0);
        shots++; status="SHOT"; prevZ=puck.position.z;
    }
    private void FixedUpdate()
    {
        if(manager!=null&&!manager.Practice)return;
        Vector3 p=puck.position;
        if(!scored && prevZ<goalZ && p.z>=goalZ && Mathf.Abs(p.x)<.84f && p.y<.3f){
            goals++; scored=true; status="GOAL!"; puck.linearVelocity*=.2f;
        }
        prevZ=p.z;
        if(p.y < -2) ResetPuck();
    }
    private void ResetPuck()
    {
        puck.position=start; puck.linearVelocity=Vector3.zero; puck.angularVelocity=Vector3.zero; puck.rotation=Quaternion.identity; scored=false; prevZ=start.z; status="DRAG toward the goal to shoot";
    }
    private void OnGUI()
    {
        if(manager!=null&&!manager.Practice)return;
        float u=Mathf.Clamp(Screen.height/540f,.7f,2.5f);
        var matrix=GUI.matrix; GUI.matrix=Matrix4x4.Scale(new Vector3(u,u,1));
        float w=Screen.width/u,h=Screen.height/u;
        var header=new GUIStyle(GUI.skin.box){fontSize=22,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter};
        var label=new GUIStyle(GUI.skin.label){fontSize=14,alignment=TextAnchor.MiddleCenter};
        GUI.Box(new Rect(w/2-155,12,310,56),"ICE LAB  /  GOALS "+goals+"    SHOTS "+shots,header);
        if(manager!=null&&GUI.Button(new Rect(12,12,116,46),"CLUB MENU"))manager.EndPractice();
        GUI.Box(new Rect(w/2-145,h-108,290,31),status,label);
        if(GUI.Button(new Rect(w/2-70,h-65,140,46),"RESET PUCK")) ResetPuck();
        GUI.matrix=matrix;
    }
}
