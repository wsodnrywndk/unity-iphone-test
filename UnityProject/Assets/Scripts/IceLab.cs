using UnityEngine;
using UnityEngine.Rendering;

public sealed class IceLab : MonoBehaviour
{
    private Rigidbody puck;
    private Camera view;
    private Material ice, white, blue, red, yellow, steel, black, crowd, dark;
    private Vector2 pointer;
    private float prevZ;
    private bool dragging, scored;
    private int goals, shots;
    private string status = "DRAG toward the goal to shoot";
    private const float goalZ = 19.2f;
    private static readonly Vector3 start = new Vector3(0, .08f, 8.0f);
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
    private void Awake()
    {
        Application.targetFrameRate=60;
        QualitySettings.antiAliasing=2;
        QualitySettings.shadowDistance=40;
        Physics.gravity=new Vector3(0,-9.81f,0);
        sliding=new PhysicsMaterial("Ice") { dynamicFriction=.015f,staticFriction=.02f,bounciness=.02f,frictionCombine=PhysicsMaterialCombine.Minimum };
        bumper=new PhysicsMaterial("Board") { dynamicFriction=.015f,staticFriction=.02f,bounciness=.68f,bounceCombine=PhysicsMaterialCombine.Maximum,frictionCombine=PhysicsMaterialCombine.Minimum };
        ice=Mat(new Color(.77f,.86f,.91f),.81f); white=Mat(new Color(.88f,.92f,.94f)); blue=Mat(new Color(.035f,.19f,.52f));
        red=Mat(new Color(.66f,.031f,.045f),.55f); yellow=Mat(new Color(.95f,.7f,.1f)); steel=Mat(new Color(.53f,.65f,.72f),.78f);
        black=Mat(new Color(.025f,.028f,.034f)); crowd=Mat(new Color(.17f,.26f,.35f)); dark=Mat(new Color(.055f,.08f,.11f));
        RenderSettings.ambientMode=AmbientMode.Flat; RenderSettings.ambientLight=new Color(.65f,.70f,.78f);
        RenderSettings.fog=true; RenderSettings.fogColor=new Color(.09f,.13f,.19f); RenderSettings.fogMode=FogMode.Linear; RenderSettings.fogStartDistance=40; RenderSettings.fogEndDistance=95;
        var sun=new GameObject("Arena key light").AddComponent<Light>(); sun.type=LightType.Directional; sun.color=new Color(.92f,.94f,1); sun.intensity=1.25f; sun.shadows=LightShadows.Soft; sun.transform.rotation=Quaternion.Euler(52,-26,0);
        var fill=new GameObject("Arena fill").AddComponent<Light>(); fill.type=LightType.Directional; fill.intensity=.42f; fill.color=new Color(.72f,.85f,1f); fill.transform.rotation=Quaternion.Euler(40,148,0);
        view=new GameObject("Main Camera").AddComponent<Camera>(); view.gameObject.tag="MainCamera"; view.clearFlags=CameraClearFlags.SolidColor; view.backgroundColor=new Color(.045f,.074f,.12f); view.fieldOfView=50; view.nearClipPlane=.12f; view.farClipPlane=100;
        view.transform.position=new Vector3(0,9.7f,-7.9f); view.transform.LookAt(new Vector3(0,0,15.5f));
        Box("Ice surface",new Vector3(0,-.18f,0),new Vector3(26,.36f,48),ice,true).GetComponent<Collider>().sharedMaterial=sliding;
        for(int s=-1;s<=1;s+=2){
          Box("Side board",new Vector3(s*13.08f,.57f,0),new Vector3(.18f,1.14f,48),white,true);
          Box("Side kickplate",new Vector3(s*12.97f,.12f,0),new Vector3(.04f,.24f,48),yellow);
          Box("Side cap",new Vector3(s*13.08f,1.18f,0),new Vector3(.24f,.08f,48),red);
          Box("End board",new Vector3(0,.57f,s*24.08f),new Vector3(26.1f,1.14f,.18f),white,true);
          Box("End kickplate",new Vector3(0,.12f,s*23.97f),new Vector3(26,.24f,.04f),yellow);
          Box("End cap",new Vector3(0,1.18f,s*24.08f),new Vector3(26.25f,.08f,.24f),red);
          for(int i=0;i<5;i++){
            Box("Stand tier",new Vector3(s*(14.7f+i*1.08f),.43f+i*.59f,0),new Vector3(1.05f,.83f,49.0f),i%2==0?crowd:dark);
          }
          for(int i=0;i<25;i++) Box("Glass bracket",new Vector3(s*13.08f,1.84f,-24+i*2),new Vector3(.065f,1.35f,.065f),steel);
          Line(new Vector3(-13,.012f,s*8),new Vector3(13,.012f,s*8),.17f,blue);
          Line(new Vector3(-13,.012f,s*19.2f),new Vector3(13,.012f,s*19.2f),.055f,red);
          for(int x=-1;x<=1;x+=2) Ring(x*6.2f,s*13.0f,3.7f,red);
        }
        Line(new Vector3(-13,.012f,0),new Vector3(13,.012f,0),.12f,red); Ring(0,0,4.1f,blue);
        var crease=Shape(PrimitiveType.Cylinder,"Goal crease",new Vector3(0,.016f,goalZ-.64f),new Vector3(2.7f,.005f,2.2f),Mat(new Color(.34f,.59f,.82f),.7f),false);
        const float half=.915f, top=1.22f, rear=1.02f, r=.045f;
        Tube(new Vector3(-half,0,goalZ),new Vector3(-half,top,goalZ),r,red,true);
        Tube(new Vector3(half,0,goalZ),new Vector3(half,top,goalZ),r,red,true);
        Tube(new Vector3(-half,top,goalZ),new Vector3(half,top,goalZ),r,red);
        for(int s=-1;s<=1;s+=2){
          Tube(new Vector3(s*half,.04f,goalZ),new Vector3(s*half,.04f,goalZ+rear),r,red,true);
          Tube(new Vector3(s*half,top,goalZ),new Vector3(s*half,.04f,goalZ+rear),.026f,steel);
        }
        Tube(new Vector3(-half,.04f,goalZ+rear),new Vector3(half,.04f,goalZ+rear),r,red,true);
        for(int i=0;i<=16;i++){
          float x=-half+2*half*i/16;
          Tube(new Vector3(x,top,goalZ),new Vector3(x,.065f,goalZ+rear),.006f,white);
        }
        for(int i=0;i<=12;i++){
          float t=i/12f;
          Tube(new Vector3(-half,Mathf.Lerp(top,.065f,t),Mathf.Lerp(goalZ,goalZ+rear,t)),new Vector3(half,Mathf.Lerp(top,.065f,t),Mathf.Lerp(goalZ,goalZ+rear,t)),.006f,white);
          foreach(int s in new[]{-1,1}) Tube(new Vector3(s*half,Mathf.Lerp(top,.065f,t),Mathf.Lerp(goalZ,goalZ+rear,t)),new Vector3(s*half,.065f,Mathf.Lerp(goalZ,goalZ+rear,t)),.006f,white);
        }
        var p=Shape(PrimitiveType.Cylinder,"Puck",start,new Vector3(.152f,.038f,.152f),black,false);
        var mesh=p.AddComponent<MeshCollider>(); mesh.sharedMesh=p.GetComponent<MeshFilter>().sharedMesh; mesh.convex=true; mesh.sharedMaterial=sliding;
        puck=p.AddComponent<Rigidbody>(); puck.mass=.165f; puck.linearDamping=.075f; puck.angularDamping=.09f; puck.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic; puck.interpolation=RigidbodyInterpolation.Interpolate; puck.constraints=RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        prevZ=start.z;
    }
    private void Update()
    {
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
        float u=Mathf.Clamp(Screen.height/540f,.7f,2.5f);
        var matrix=GUI.matrix; GUI.matrix=Matrix4x4.Scale(new Vector3(u,u,1));
        float w=Screen.width/u,h=Screen.height/u;
        var header=new GUIStyle(GUI.skin.box){fontSize=22,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter};
        var label=new GUIStyle(GUI.skin.label){fontSize=14,alignment=TextAnchor.MiddleCenter};
        GUI.Box(new Rect(w/2-155,12,310,56),"ICE LAB  /  GOALS "+goals+"    SHOTS "+shots,header);
        GUI.Box(new Rect(w/2-145,h-108,290,31),status,label);
        if(GUI.Button(new Rect(w/2-70,h-65,140,46),"RESET PUCK")) ResetPuck();
        GUI.matrix=matrix;
    }
}
