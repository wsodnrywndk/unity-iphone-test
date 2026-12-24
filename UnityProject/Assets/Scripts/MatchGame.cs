using UnityEngine;
using System;
using System.Linq;
using System.Collections.Generic;

/// <summary>Real-time hockey, 5 skaters and a goalie per side. SI units, fixed-step puck physics.</summary>
public sealed class MatchGame : MonoBehaviour
{
    const float HalfW=12.65f, HalfL=29.5f, Goal=IceLab.goalZ;
    const float PeriodSeconds=120f;
    public bool Active {get;private set;}
    sealed class Skater
    {
        public GameObject root; public ClubManager.Player player; public int side,role; public Vector3 pos,vel,face;
        public HockeyMotion motion; public Vector3 prevPos,prevFace,releaseTarget; public float cool,releaseTime,releaseSpeed,releaseLift; public int pendingAction;
    }
    // Procedural animation over the original Blender skin. All coordinates are metres in
    // player root-space. FK only for expressive joints, analytical IK for feet and hands.
    sealed class HockeyMotion
    {
        readonly Transform model,hip,torso,head,stick;
        readonly Transform[] bones;
        readonly Quaternion[] bindQ; readonly Vector3[] bindP;
        readonly Limb left,right,armLeft,armRight;
        readonly Vector3 hipBind,stickBind,bladeOffset,lowerGrip,upperGrip;
        readonly Quaternion stickBindRot;
        readonly float handed,scale;
        float phase,pace,sideLean,brake,charge,actionT=10f;
        int action;
        Vector3 lastVelocity;
        public bool Ready {get;private set;}
        sealed class Limb
        {
            public Transform a,b,c;public Vector3 endInB,restEnd;
            public Quaternion restEndRot;public float lenA,lenB;
            public Limb(Transform root,Transform first,Transform second,Transform end,Vector3 virtualEnd)
            {
                a=first;b=second;c=end;
                Vector3 tip=end!=null?end.position:root.TransformPoint(virtualEnd);
                endInB=b.InverseTransformPoint(tip);
                restEnd=root.InverseTransformPoint(tip);
                restEndRot=end!=null?Quaternion.Inverse(root.rotation)*end.rotation:Quaternion.identity;
                lenA=Vector3.Distance(a.position,b.position);lenB=Vector3.Distance(b.position,tip);
            }
            public void Solve(Vector3 target,Vector3 hint,Quaternion endRot)
            {
                Vector3 start=a.position,d=target-start;
                float raw=d.magnitude;if(raw<.0001f||lenA<.01f||lenB<.01f)return;
                Vector3 axis=d/raw;float reach=Mathf.Clamp(raw,Mathf.Abs(lenA-lenB)+.003f,lenA+lenB-.004f);
                Vector3 pole=Vector3.ProjectOnPlane(hint,axis);
                if(pole.sqrMagnitude<.0001f)pole=Vector3.ProjectOnPlane(Vector3.forward,axis);
                if(pole.sqrMagnitude<.0001f)pole=Vector3.ProjectOnPlane(Vector3.right,axis);
                pole.Normalize();
                float along=(lenA*lenA-lenB*lenB+reach*reach)/(2f*reach);
                float height=Mathf.Sqrt(Mathf.Max(0,lenA*lenA-along*along));
                Vector3 joint=start+axis*along+pole*height;
                a.rotation=Quaternion.FromToRotation(b.position-start,joint-start)*a.rotation;
                Vector3 goal=start+axis*reach;
                b.rotation=Quaternion.FromToRotation(b.TransformPoint(endInB)-b.position,goal-b.position)*b.rotation;
                if(c!=null)c.rotation=endRot;
            }
        }
        static float Damp(float a,float b,float dt,float rate)=>Mathf.Lerp(a,b,1-Mathf.Exp(-rate*dt));
        static float Smooth(float t){t=Mathf.Clamp01(t);return t*t*(3-2*t);}
        public HockeyMotion(Transform root,Transform[] all,int seed,bool goalie)
        {
            model=root;hip=Joint(all,"Hip");torso=Joint(all,"Torso");head=Joint(all,"Head");stick=Joint(all,"Stick");
            var tl=Joint(all,"Thigh_L");var tr=Joint(all,"Thigh_R");
            var sl=Joint(all,"Shin_L");var sr=Joint(all,"Shin_R");var fl=Joint(all,"Skate_L");var fr=Joint(all,"Skate_R");
            var al=Joint(all,"Arm_L");var ar=Joint(all,"Arm_R");var el=Joint(all,"Forearm_L");var er=Joint(all,"Forearm_R");
            bones=new[]{hip,torso,head,stick,tl,tr,sl,sr,fl,fr,al,ar,el,er};
            if(bones.Any(b=>b==null))return;
            // Correct the model's imported forward/centre using the actual knee geometry.
            // The pivot marks the player, not the centre of the extended hockey stick.
            Transform imported=hip;while(imported.parent!=null&&imported.parent!=root)imported=imported.parent;
            Vector3 forward=Vector3.ProjectOnPlane((sl.position+sr.position)-(tl.position+tr.position),root.up);
            if(forward.sqrMagnitude>.01f&&Vector3.Dot(forward,root.forward)<0)
                imported.RotateAround(hip.position,root.up,180);
            imported.position-=Vector3.ProjectOnPlane(hip.position-root.position,root.up);
            bindQ=bones.Select(b=>b.localRotation).ToArray();bindP=bones.Select(b=>b.localPosition).ToArray();
            hipBind=root.InverseTransformPoint(hip.position);
            stickBind=root.InverseTransformPoint(stick.position);
            stickBindRot=Quaternion.Inverse(root.rotation)*stick.rotation;
            handed=Mathf.Sign(root.InverseTransformPoint(tr.position).x-root.InverseTransformPoint(tl.position).x);
            if(handed==0)handed=1;
            scale=Vector3.Distance(tl.position,sl.position)/(goalie?.414f:.486f);
            scale=Mathf.Clamp(scale,.7f,1.3f);
            left=new Limb(root,tl,sl,fl,Vector3.zero);right=new Limb(root,tr,sr,fr,Vector3.zero);
            // Source stick contact landmarks measured from the Blender vertices (blade and gloves).
            bladeOffset=new Vector3(handed*.385f,-.779f,.699f)*scale;
            lowerGrip=stickBind+new Vector3(handed*.008f,.035f,-.065f)*scale;
            upperGrip=stickBind+new Vector3(-handed*.17f,.37f,-.22f)*scale;
            if(goalie)upperGrip=root.InverseTransformPoint(el.position)+new Vector3(-handed*.06f,-.10f,.06f);
            armLeft=new Limb(root,al,el,null,upperGrip);armRight=new Limb(root,ar,er,null,lowerGrip);
            phase=seed*.173f;Ready=true;
        }
        public void Reset(){pace=sideLean=brake=charge=0;action=0;actionT=10;lastVelocity=Vector3.zero;}
        public void Trigger(int kind){action=kind;actionT=0;}
        void Restore()
        {
            for(int i=0;i<bones.Length;i++){bones[i].localPosition=bindP[i];bones[i].localRotation=bindQ[i];}
        }
        // Each skate contacts the ice for 66% of a cycle, then recovers with a short lift.
        // The opposing 50% phase offset guarantees at least one support skate at all times.
        Vector3 Foot(Limb limb,float t,float sign,float drive,float stop,float lean,out float toe,out float edge)
        {
            float u=Mathf.Repeat(t,1f);float push,lift,back;
            if(u<.66f){float s=Smooth(u/.66f);push=s;back=s;lift=0;}
            else {float r=(u-.66f)/.34f;push=1-Smooth(r);back=push;lift=Mathf.Sin(Mathf.PI*r)*.105f;}
            float recover=Mathf.Clamp01(drive);
            Vector3 offset=new Vector3(sign*(.04f+.29f*push*recover+.09f*stop),lift*recover,
                (.10f-.40f*back)*recover-.06f*stop);
            offset.x+=lean*.025f;
            toe=sign*(9f+31f*push*recover+stop*44f);
            edge=-sign*(4f+14f*push*recover)+lean*11;
            return limb.restEnd+offset*scale;
        }
        public void Pose(Vector3 vel,Vector3 face,Vector3 puckLocal,float hold,bool possession,bool goalie,bool faceoff,float dt)
        {
            if(!Ready)return;dt=Mathf.Clamp(dt,0,.05f);Restore();
            Vector3 v=model.InverseTransformDirection(vel);
            float speed=vel.magnitude;
            Vector3 accel=dt>.00001f?(vel-lastVelocity)/dt:Vector3.zero;lastVelocity=vel;
            Vector3 localAccel=model.InverseTransformDirection(accel);
            float target=Mathf.Clamp01((speed-.3f)/5.5f);pace=Damp(pace,target,dt,9);
            sideLean=Damp(sideLean,Mathf.Clamp(localAccel.x/7.5f+v.x/10f,-1,1),dt,7);
            float decel=speed>.6f?-Vector3.Dot(accel,vel.normalized):0;
            brake=Damp(brake,Mathf.Clamp01((decel-2.5f)/5f),dt,10);
            charge=Damp(charge,hold,dt,11);
            if(pace>.035f)phase+=dt*Mathf.Lerp(.62f,1.78f,Mathf.Clamp01(speed/9f));
            actionT+=dt;
            float shoot=0,pass=0,poke=0,save=0;
            if(action==1){shoot=actionT<.14f?Smooth(actionT/.14f):1-Smooth((actionT-.14f)/.48f);}
            if(action==2){pass=actionT<.09f?Smooth(actionT/.09f):1-Smooth((actionT-.09f)/.27f);}
            if(action==3)poke=actionT<.10f?Smooth(actionT/.10f):1-Smooth((actionT-.10f)/.27f);
            if(action==4)save=actionT<.11f?Smooth(actionT/.11f):1-Smooth((actionT-.11f)/.65f);
            float breath=Mathf.Sin(Time.time*2.1f+phase*.7f)*.006f;
            float sway=Mathf.Sin(phase*2*Mathf.PI)*pace;
            float knee=goalie?.08f+save*.25f:.035f+.075f*pace+.07f*brake+.04f*charge+(faceoff?.045f:0);
            float weight=goalie?Mathf.Clamp(v.x*.02f,-.055f,.055f):sway*.045f+sideLean*.06f;
            hip.position=model.TransformPoint(hipBind+new Vector3(weight,-knee+breath,goalie?-.015f:-.045f*pace));
            hip.rotation=Quaternion.AngleAxis(-sideLean*9f,model.forward)*Quaternion.AngleAxis(sway*3f,model.up)*hip.rotation;
            torso.rotation=Quaternion.AngleAxis(7*pace+5*brake+charge*8+(goalie?save*9:0),model.right)
                *Quaternion.AngleAxis((charge*-22+shoot*34+pass*19)*handed,model.up)
                *Quaternion.AngleAxis(-sideLean*9f-sway*3f,model.forward)*torso.rotation;
            Vector3 look=Vector3.ProjectOnPlane(model.TransformDirection(puckLocal),model.up);
            float lookYaw=look.sqrMagnitude>.05f?Mathf.Clamp(Vector3.SignedAngle(model.forward,look.normalized,model.up),-37,37):0;
            head.rotation=Quaternion.AngleAxis(lookYaw*.64f,model.up)*Quaternion.AngleAxis(-4-7*pace,model.right)*head.rotation;
            float lsign=Mathf.Sign(left.restEnd.x),rsign=Mathf.Sign(right.restEnd.x);if(lsign==0)lsign=-handed;if(rsign==0)rsign=handed;
            float lt,le,rt,re;Vector3 lf,rf;
            if(goalie){
                float sh=Mathf.Clamp(v.x/3.8f,-1,1);
                float walk=Mathf.Abs(sh)*Mathf.Sin(phase*2*Mathf.PI);
                lf=left.restEnd+new Vector3(lsign*(.045f+save*.23f)+sh*.09f,.045f*Mathf.Max(0,walk)*(1-save),.025f*save)*scale;
                rf=right.restEnd+new Vector3(rsign*(.045f+save*.23f)+sh*.09f,.045f*Mathf.Max(0,-walk)*(1-save),.025f*save)*scale;
                lt=lsign*(8+save*55);rt=rsign*(8+save*55);le=lsign*save*10;re=rsign*save*10;
            }else{
                lf=Foot(left,phase,lsign,pace,brake,sideLean,out lt,out le);rf=Foot(right,phase+.5f,rsign,pace,brake,sideLean,out rt,out re);
                if(faceoff){lf.z-=.07f;rf.z+=.07f;}
            }
            // Fix blade height in contact; the ankle/boot geometry follows exact segment lengths.
            Quaternion lr=Quaternion.AngleAxis(lt,model.up)*Quaternion.AngleAxis(le*.55f,model.forward)*model.rotation*left.restEndRot;
            Quaternion rr=Quaternion.AngleAxis(rt,model.up)*Quaternion.AngleAxis(re*.55f,model.forward)*model.rotation*right.restEndRot;
            left.Solve(model.TransformPoint(lf),model.forward+model.right*lsign*(.15f+save*.6f),lr);
            right.Solve(model.TransformPoint(rf),model.forward+model.right*rsign*(.15f+save*.6f),rr);
            if(goalie){
                // Goalie glove and blocker save pose; stick stays with blocker.
                Vector3 gl=upperGrip+new Vector3(-handed*.10f*save,.14f*save,.10f*save);
                Vector3 gr=lowerGrip+new Vector3(handed*.13f*save,-.16f*save,.10f*save);
                armLeft.Solve(model.TransformPoint(gl),-model.right*handed-model.up*.25f,Quaternion.identity);
                armRight.Solve(model.TransformPoint(gr),model.right*handed-model.up*.25f,Quaternion.identity);
            }else{
                // Stick, hands and torso share a single stroke. The blade approaches the puck
                // for possession and stays low while skating; only the shot follow-through lifts it.
                float sweep=handed*(-24*charge+38*shoot+22*pass+6*sway);
                Quaternion yaw=Quaternion.AngleAxis(sweep,Vector3.up);
                float follow=Mathf.Max(shoot-.37f,0);
                Vector3 restBlade=stickBind+bladeOffset;
                Vector3 blade=restBlade;
                blade.x=Mathf.Lerp(restBlade.x,handed*.25f, possession?.82f:.34f)+handed*(.13f*sway-.20f*charge+.17f*shoot);
                blade.y=restBlade.y+follow*.40f;
                blade.z=Mathf.Lerp(restBlade.z,.88f,possession?.82f:.35f)+.17f*poke-.19f*charge+.08f*pass;
                Vector3 pivot=blade-yaw*bladeOffset;
                pivot=stickBind+Vector3.ClampMagnitude(pivot-stickBind,.30f);
                Vector3 gl=pivot+yaw*(upperGrip-stickBind),gr=pivot+yaw*(lowerGrip-stickBind);
                armLeft.Solve(model.TransformPoint(gl),-model.right*handed-model.up*.23f,Quaternion.identity);
                armRight.Solve(model.TransformPoint(gr),model.right*handed-model.up*.20f,Quaternion.identity);
                stick.position=model.TransformPoint(pivot);
                stick.rotation=model.rotation*yaw*stickBindRot;
            }
        }
    }
    IceLab rink;ClubManager manager;Camera cam;Rigidbody puck;ClubManager.Team user,opp;
    Skater[] players=new Skater[12]; int selected=0,owner=-1,passTarget=-1,lastTouch=-1,userGoals=0,oppGoals=0,userShots=0,oppShots=0,period=1,aimFinger=-1,shotFinger=-1;
    float elapsed,faceoff,releaseLock,aiTimer,shotHold,pauseTimer,goalBanner,prevZ;
    bool paused,ended,shootRequested,passRequested,pokeRequested,switchRequested,shooting,ot;
    Vector2 move,joy;
    Vector3 camAt; string message="ВБРАСЫВАНИЕ"; Font font;Texture2D logoA,logoB; GameObject marker,puckMarker; Material markerMat;
    readonly Color ui=new Color(.025f,.052f,.088f,.92f), cyan=new Color(.18f,.89f,.91f), white=new Color(.96f,.98f,1);
    int Dir(int side)=>side==0?1:-1;
    static Vector3 Flat(Vector3 v){v.y=0;return v;}
    static float Dist(Vector3 a,Vector3 b)=>Flat(a-b).magnitude;
    Vector3 GoalFor(int side)=>new Vector3(0,0,Dir(side)*Goal);
    Skater Human=>players[selected];
    bool initializing;
    string initializationError;
    public void StartMatch(IceLab host,ClubManager menu,ClubManager.Team home,ClubManager.Team opponent)
    {
        manager=menu; rink=host; font=Resources.Load<Font>("KHL/Russian"); initializing=true;
        StartCoroutine(InitializeDeferred(host,menu,home,opponent));
    }
    System.Collections.IEnumerator InitializeDeferred(IceLab host,ClubManager menu,ClubManager.Team home,ClubManager.Team opponent)
    {
        yield return null;
        try { InitializeMatch(host,menu,home,opponent); }
        catch(Exception ex){initializationError=ex.GetType().Name+": "+ex.Message;Debug.LogException(ex);Active=false;}
        initializing=false;
    }
    void InitializeMatch(IceLab host,ClubManager menu,ClubManager.Team home,ClubManager.Team opponent)
    {
        rink=host;manager=menu;cam=host.View;puck=host.Puck;user=home;opp=opponent; rink.HidePractice();
        font=Resources.Load<Font>("KHL/Russian");logoA=Resources.Load<Texture2D>("KHL/"+user.id+"_logo");logoB=Resources.Load<Texture2D>("KHL/"+opp.id+"_logo");
        for(int side=0;side<2;side++){
            var t=side==0?user:opp;
            var f=t.players.Where(p=>p.pos=="F").OrderByDescending(p=>p.rating).Take(3).ToArray();
            var d=t.players.Where(p=>p.pos=="D").OrderByDescending(p=>p.rating).Take(2).ToArray();
            var g=t.players.Where(p=>p.pos=="G").OrderByDescending(p=>p.rating).FirstOrDefault()??t.players[0];
            Color c1,c2; ColorUtility.TryParseHtmlString(user.homeColor,out c1);ColorUtility.TryParseHtmlString(opp.awayColor,out c2);
            string variant=side==0?"home":"away";
            if(side==1 && Vector3.Distance(new Vector3(c1.r,c1.g,c1.b),new Vector3(c2.r,c2.g,c2.b))<.35f)variant="home";
            for(int role=0;role<6;role++){
                var p=new Skater{side=side,role=role,player=role<3?(role<f.Length?f[role]:t.players[role]):role<5?(role-3<d.Length?d[role-3]:t.players[role]):g};
                // Imported original Blender meshes, including helmet, face, pads, stick and skate geometry.
                p.root=rink.PlayerModel(role==5?"goalie":"skater",t,variant,Vector3.zero,side==0?0:180);
                if(p.root==null)throw new InvalidOperationException("Player model failed to import: "+t.name);
                var all=p.root.GetComponentsInChildren<Transform>(true);
                p.motion=new HockeyMotion(p.root.transform,all,side*6+role,role==5);
                if(!p.motion.Ready)Debug.LogWarning("Missing original Blender rig: "+t.name);
                players[side*6+role]=p;
            }
        }
        // Position all skaters first; optional visual markers must never block match startup.
        ResetFaceoff(); cam.fieldOfView=49; camAt=Vector3.zero;
        marker=TryMarker("Selected player marker",1.2f,new Color(.12f,.85f,.91f));
        puckMarker=TryMarker("Puck visibility marker",.46f,new Color(.13f,.27f,.39f));
        Active=true; Debug.Log("MATCH READY: 12 skaters positioned; HOCKEY MOTION IK V3");
    }
    GameObject TryMarker(string name,float scale,Color color)
    {
        try {
            var model=new GameObject(name);
            var source=puck.GetComponent<MeshFilter>();
            if(source==null||source.sharedMesh==null){Destroy(model);return null;}
            var mesh=model.AddComponent<MeshFilter>();mesh.sharedMesh=source.sharedMesh;
            var renderer=model.AddComponent<MeshRenderer>();renderer.sharedMaterial=rink.ColorMaterial(color);
            model.transform.localScale=new Vector3(scale,.004f,scale);return model;
        }catch(Exception ex){Debug.LogWarning("Optional marker: "+ex.Message);return null;}
    }
    static Transform Joint(Transform[] ts,string name)=>ts.FirstOrDefault(t=>t.name==name) ?? ts.FirstOrDefault(t=>t.name.StartsWith(name+"."));
    void ResetFaceoff()
    {
        Vector3[] basePos={new Vector3(0,0,-1.3f),new Vector3(-5.5f,0,-3.3f),new Vector3(5.5f,0,-3.3f),new Vector3(-5.1f,0,-10.5f),new Vector3(5.1f,0,-10.5f),new Vector3(0,0,-25.5f)};
        owner=-1; passTarget=-1; lastTouch=-1; releaseLock=.6f; faceoff=1.45f; selected=0; move=Vector2.zero;shooting=false;aimFinger=-1;shotFinger=-1; ++aiTimer;
        puck.isKinematic=false; puck.position=new Vector3(0,.08f,0);puck.linearVelocity=Vector3.zero;puck.angularVelocity=Vector3.zero;prevZ=0;
        for(int i=0;i<players.Length;i++){var p=players[i];p.pos=basePos[p.role]*Dir(p.side);p.vel=Vector3.zero;p.face=Vector3.forward*Dir(p.side);p.prevPos=p.pos;p.prevFace=p.face;p.root.transform.SetPositionAndRotation(p.pos,Quaternion.LookRotation(p.face));p.cool=0;p.pendingAction=0;p.releaseTime=0;p.motion?.Reset();}
        message="ВБРАСЫВАНИЕ";
    }
    void Update()
    {
        if(!Active)return;
        if(Input.GetKeyDown(KeyCode.Escape))paused=!paused;
        if(ended||paused){move=Vector2.zero;return;}
        if(Input.touchCount==0){
            move=new Vector2((Input.GetKey(KeyCode.D)||Input.GetKey(KeyCode.RightArrow)?1:0)-(Input.GetKey(KeyCode.A)||Input.GetKey(KeyCode.LeftArrow)?1:0),(Input.GetKey(KeyCode.W)||Input.GetKey(KeyCode.UpArrow)?1:0)-(Input.GetKey(KeyCode.S)||Input.GetKey(KeyCode.DownArrow)?1:0)); if(move.sqrMagnitude>1)move.Normalize();
            if(Input.GetKeyDown(KeyCode.Space)){shooting=true;shotHold=0;}
            if(Input.GetKeyUp(KeyCode.Space)&&shooting){shootRequested=true;shooting=false;}
            if(Input.GetKeyDown(KeyCode.F))passRequested=true;
            if(Input.GetKeyDown(KeyCode.Q))pokeRequested=true;
            if(Input.GetKeyDown(KeyCode.E))switchRequested=true;
        }
        else{
            for(int i=0;i<Input.touchCount;i++){
                Touch t=Input.GetTouch(i); Vector2 p=new Vector2(t.position.x/Screen.width,t.position.y/Screen.height);
                if(t.phase==TouchPhase.Began){
                    if(p.x<.42f && p.y<.58f){if(aimFinger<0){aimFinger=t.fingerId;joy=t.position;}}
                    else if(p.x>.80f&&p.y<.47f){shotFinger=t.fingerId;shooting=true;shotHold=0;}
                    else if(p.x>.62f&&p.y<.28f)passRequested=true;
                    else if(p.x>.62f&&p.x<.80f&&p.y<.47f)pokeRequested=true;
                    else if(p.x>.80f&&p.y>=.47f&&p.y<.64f)switchRequested=true;
                }
                if(t.fingerId==aimFinger){if(t.phase==TouchPhase.Ended||t.phase==TouchPhase.Canceled){aimFinger=-1;move=Vector2.zero;}else move=Vector2.ClampMagnitude((t.position-joy)/(Mathf.Min(Screen.width,Screen.height)*.14f),1);}
                if(t.fingerId==shotFinger&&(t.phase==TouchPhase.Ended||t.phase==TouchPhase.Canceled)){if(t.phase!=TouchPhase.Canceled)shootRequested=true;shotFinger=-1;shooting=false;}
            }
        }
        if(shooting)shotHold=Mathf.Min(1.1f,shotHold+Time.deltaTime);
        if(switchRequested){SwitchPlayer();switchRequested=false;}
        if(passRequested){if(owner==selected)Pass(selected,true);else SwitchPlayer();passRequested=false;}
        if(pokeRequested){Poke(selected,true);pokeRequested=false;}
        if(shootRequested){if(owner==selected)Shoot(selected,Mathf.Lerp(22,39,shotHold/1.1f),true);else Poke(selected,true);shootRequested=false;}
    }
    void FixedUpdate()
    {
        if(!Active||paused||ended)return;
        float dt=Time.fixedDeltaTime;
        if(faceoff>0){foreach(var sk in players){sk.prevPos=sk.pos;sk.prevFace=sk.face;}faceoff-=dt;if(faceoff<=0){message="ИГРА";releaseLock=0;}return;}
        if(goalBanner>0){foreach(var sk in players){sk.prevPos=sk.pos;sk.prevFace=sk.face;}goalBanner-=dt;if(goalBanner<=0){if(ot){Finish();return;}ResetFaceoff();}return;}
        elapsed+=dt;
        if(elapsed>=PeriodSeconds){if(period<3){period++;elapsed=0;ResetFaceoff();return;} if(userGoals!=oppGoals){Finish();return;}ot=true;elapsed=0;ResetFaceoff();return;}
        releaseLock=Mathf.Max(0,releaseLock-dt);aiTimer-=dt;
        Vector3 pp=puck.position;Vector3 focus=owner>=0?players[owner].pos:Flat(pp);
        int chaseHome=Nearest(focus,0),chaseAway=Nearest(focus,1);
        for(int i=0;i<players.Length;i++){
            Skater p=players[i];p.prevPos=p.pos;p.prevFace=p.face;p.cool=Mathf.Max(0,p.cool-dt);
            if(p.pendingAction!=0){
                if(owner!=i){p.pendingAction=0;}
                else {p.releaseTime-=dt;if(p.releaseTime<=0){
                    int kind=p.pendingAction;p.pendingAction=0;Release(i,p.releaseTarget,p.releaseSpeed,p.releaseLift);
                    if(kind==1){if(p.side==0)userShots++;else oppShots++;message="БРОСОК";}else message="ПЕРЕДАЧА";
                }}
            }
            Vector3 desire=Vector3.zero;float speed=8.1f+(p.player.rating-75)*.045f;
            if(p.role==5){GuardGoal(p,pp,dt);continue;}
            if(i==selected){desire=new Vector3(move.x,0,move.y)*speed;}
            else{
                int dir=Dir(p.side);bool own=owner>=0&&players[owner].side==p.side;bool withPuck=owner==i;
                bool chasing=(p.side==0?chaseHome:chaseAway)==i;
                Vector3 target;
                if(withPuck){
                    Vector3 goal=GoalFor(p.side);float distance=Dist(p.pos,goal);float lane=Mathf.Clamp(p.pos.x,-5,5);
                    target=new Vector3(lane*.3f,0,dir*(Goal-3.7f));
                    if(distance<13f&&p.cool<=0){if(distance<7.5f||UnityEngine.Random.value<dt*1.2f){Shoot(i,Mathf.Lerp(26,37,UnityEngine.Random.value),false);}}
                    else if(p.cool<=0&&UnityEngine.Random.value<dt*.22f)Pass(i,false);
                }
                else if(chasing&&!own)target=focus;
                else {
                    float z;
                    float lane=(p.role==1||p.role==3)?-1:(p.role==2||p.role==4)?1:0;
                    if(p.role<3){z=own?focus.z+dir*(p.role==0?3.0f:5.2f):focus.z-dir*(p.role==0?3f:4.4f);}
                    else z=focus.z-dir*(own?9.5f:7.5f);
                    float x=lane*(p.role<3?6.7f:5.3f)+focus.x*.26f;
                    target=new Vector3(x,0,Mathf.Clamp(z,-24.7f,24.7f));
                }
                Vector3 delta=Flat(target-p.pos); desire=delta.normalized*Mathf.Min(speed,delta.magnitude*2.0f);
                if(!own&&owner>=0&&p.cool<=0&&Dist(p.pos,players[owner].pos)<1.3f&&players[owner].side!=p.side)Poke(i,false);
            }
            Skate(p,desire,dt,i==selected);
        }
        // Physical body separation; no teleport overlaps. Momentum stays continuous.
        for(int i=0;i<players.Length;i++)for(int j=i+1;j<players.Length;j++){
            var a=players[i];var b=players[j];if(a.role==5||b.role==5)continue;Vector3 d=Flat(a.pos-b.pos);float len=d.magnitude;
            if(len<.76f && len>.001f){Vector3 n=d/len;float corr=(.76f-len)*.5f;a.pos+=n*corr;b.pos-=n*corr;
                float relative=Vector3.Dot(a.vel-b.vel,n);if(relative<0){a.vel-=n*relative*.38f;b.vel+=n*relative*.38f;}}
        }
        // Visual poses are updated at render cadence in LateUpdate; physics remains fixed-step.
        if(owner>=0){Skater p=players[owner];Vector3 ahead=p.face*.83f+Vector3.Cross(Vector3.up,p.face)*.25f;
            puck.position=p.pos+ahead+Vector3.up*.035f;puck.linearVelocity=p.vel*.85f;puck.angularVelocity=Vector3.up*3;}
        else{
            // Physical puck remains independently simulated until a stick can settle it.
            if(releaseLock<=0 && pp.y<.34f){int best=-1;float closest=1.14f;
              for(int i=0;i<players.Length;i++){var p=players[i];if(p.role==5||p.cool>0)continue;float d=Dist(p.pos,pp);float limit=i==passTarget?1.25f:1.04f;if(d<Mathf.Min(closest,limit)&&puck.linearVelocity.magnitude< (i==passTarget?22f:12.5f)){closest=d;best=i;}}
              if(best>=0){owner=best;lastTouch=best;passTarget=-1;if(players[best].side==0)selected=best;players[best].cool=.3f;message="ВЛАДЕНИЕ";}
            }
            // Goalie pad/blocker contact, save probability responds to positioning and skill.
            for(int side=0;side<2;side++){
                int i=side*6+5;Skater g=players[i];if(lastTouch==i&&releaseLock>0)continue;
                Vector3 diff=pp-g.pos;
                if(Mathf.Abs(diff.z)<.95f&&Mathf.Abs(diff.x)<.73f&&pp.y<1.22f&&puck.linearVelocity.z*Dir(side)<-.1f){
                    float quality=Mathf.Clamp01((g.player.rating-65)/45f+.35f);float danger=Mathf.Abs(diff.x)/.73f;
                    if(UnityEngine.Random.value<quality*(1-danger*.42f)){puck.linearVelocity=new Vector3(Mathf.Sign(diff.x==0?.1f:diff.x)*5.8f,.25f,Dir(side)*12.8f);releaseLock=.38f;lastTouch=i;g.motion?.Trigger(4);message="СЕЙВ";}
                }
            }
        }
        pp=puck.position;
        if(owner<0&&pp.y<1.20f&&Mathf.Abs(pp.x)<.88f){
           if(prevZ<Goal&&pp.z>=Goal){userGoals++;GoalScored(true);}else if(prevZ>-Goal&&pp.z<=-Goal){oppGoals++;GoalScored(false);}
        }
        prevZ=pp.z;
        if(pp.y<-2||Mathf.Abs(pp.x)>15||Mathf.Abs(pp.z)>33){ResetFaceoff();}
    }
    void Skate(Skater p,Vector3 desired,float dt,bool human)
    {
        // Acceleration limited by edge push, glide and reversal braking; turns are rate-limited.
        Vector3 v=p.vel;bool moving=desired.sqrMagnitude>.02f;float speed=v.magnitude;
        Vector3 change=desired-v;float dot=moving&&speed>.2f?Vector3.Dot(desired.normalized,v.normalized):1;
        float accel=!moving?2.2f:dot<-.22f?8.5f:Mathf.Lerp(6.2f,3.3f,Mathf.Clamp01(speed/9f));
        v=Vector3.MoveTowards(v,desired,accel*dt);p.vel=Vector3.ClampMagnitude(v,9.4f);p.pos+=p.vel*dt;
        p.pos.x=Mathf.Clamp(p.pos.x,-HalfW,HalfW);p.pos.z=Mathf.Clamp(p.pos.z,-HalfL,HalfL);
        if(Mathf.Abs(p.pos.x)>HalfW-.01f)p.vel.x*=.4f;if(Mathf.Abs(p.pos.z)>HalfL-.01f)p.vel.z*=.4f;
        Vector3 face= moving?desired.normalized:p.vel.sqrMagnitude>.1f?p.vel.normalized:p.face;
        if(face.sqrMagnitude>.01f)p.face=Vector3.RotateTowards(p.face,face,Mathf.Lerp(5.6f,2.5f,Mathf.Clamp01(speed/9f))*dt,0).normalized;
    }
    void GuardGoal(Skater g,Vector3 point,float dt){int dir=Dir(g.side);float ownZ=-dir*Goal;float deep=1.1f;
        float x=Mathf.Clamp(point.x*.27f,-.77f,.77f); if(Mathf.Abs(point.z-ownZ)<10&&Mathf.Abs(point.x)<6){x=Mathf.Clamp(point.x*.57f,-.92f,.92f);deep=1.55f;}
        Vector3 wanted=new Vector3(x,0,ownZ+dir*deep);Vector3 old=g.pos;g.pos=Vector3.MoveTowards(g.pos,wanted,3.8f*dt);g.vel=(g.pos-old)/dt;
        Vector3 f=Flat(point-g.pos);if(f.sqrMagnitude>.2f)g.face=Vector3.RotateTowards(g.face,f.normalized,7*dt,0).normalized;
    }
    int Nearest(Vector3 point,int side){int start=side*6,b=start;float d=float.PositiveInfinity;for(int i=start;i<start+5;i++){float q=Dist(players[i].pos,point);if(q<d){d=q;b=i;}}return b;} // replaced below to avoid changing loop bound
    void SwitchPlayer(){if(owner>=0&&players[owner].side==0){selected=owner;return;}int best=-1;float dist=float.MaxValue;for(int i=0;i<5;i++){if(i==selected)continue;float d=Dist(players[i].pos,puck.position);if(d<dist){dist=d;best=i;}}if(best>=0)selected=best;}
    void Release(int i,Vector3 target,float speed,float lift){Skater p=players[i];Vector3 dir=Flat(target-p.pos).normalized;if(dir.sqrMagnitude<.1f)dir=p.face;owner=-1;lastTouch=i;p.cool=.65f;releaseLock=.19f;puck.position=p.pos+dir*.93f+Vector3.up*.065f;puck.linearVelocity=dir*speed+Vector3.up*lift;puck.angularVelocity=new Vector3(0,18,0);}
    void Shoot(int i,float power,bool human){
        if(owner!=i||players[i].pendingAction!=0)return;Skater p=players[i];p.motion?.Trigger(1);int dir=Dir(p.side);float x=human?Mathf.Clamp(move.x*.72f,-.78f,.78f):UnityEngine.Random.Range(-.72f,.72f);
        if(human&&Mathf.Abs(move.x)<.12f)x=-Mathf.Sign(players[(1-p.side)*6+5].pos.x+.01f)*.52f;
        passTarget=-1;p.pendingAction=1;p.releaseTime=.14f;p.releaseTarget=new Vector3(x,0,dir*(Goal+.12f));p.releaseSpeed=power;p.releaseLift=Mathf.Lerp(.02f,1.1f,(power-22f)/17f);p.cool=.65f;message="ЗАМАХ";
    }
    void Pass(int i,bool human){
        if(owner!=i||players[i].pendingAction!=0)return;Skater p=players[i];int best=-1;float score=-9999;int start=p.side*6;
        Vector3 aim=human&&move.sqrMagnitude>.12f?new Vector3(move.x,0,move.y).normalized:Vector3.forward*Dir(p.side);
        for(int j=start;j<start+5;j++){if(j==i)continue;Vector3 dif=Flat(players[j].pos-p.pos);float d=dif.magnitude;if(d<1.8f)continue;float prog=Vector3.Dot(dif.normalized,aim)*6f-d*.14f;foreach(var guard in players)if(guard.side!=p.side&&guard.role!=5){float lane=Dist(guard.pos,p.pos+dif*Mathf.Clamp01(Vector3.Dot(Flat(guard.pos-p.pos),dif)/Mathf.Max(.1f,dif.sqrMagnitude)));if(lane<1.1f)prog-=1.4f;}if(prog>score){score=prog;best=j;}}
        if(best<0)return;p.motion?.Trigger(2);passTarget=best;Vector3 target=players[best].pos+players[best].vel*.32f;float speed=Mathf.Clamp(Dist(p.pos,target)*1.55f,11f,23f);p.pendingAction=2;p.releaseTime=.09f;p.releaseTarget=target;p.releaseSpeed=speed;p.releaseLift=0;p.cool=.42f;message="ПАС";
    }
    void Poke(int i,bool human){Skater p=players[i];if(p.cool>0)return;p.cool=human?.42f:.85f;p.motion?.Trigger(3);
        if(owner>=0&&players[owner].side!=p.side&&Dist(players[owner].pos,p.pos)<(human?1.85f:1.30f)){
           int old=owner;Vector3 d=Flat(puck.position-players[old].pos);owner=-1;players[old].cool=.75f;passTarget=-1;lastTouch=i;releaseLock=.14f;puck.linearVelocity=d.normalized*6f+p.vel*.35f; message="ОТБОР";
        }else if(owner<0&&Dist(p.pos,puck.position)<1.32f){owner=i;lastTouch=i;if(p.side==0)selected=i;message="ПОДБОР";}
    }
    void GoalScored(bool home){message=home?"ГОООЛ!":"ГОЛ СОПЕРНИКА";goalBanner=2.4f;owner=-1;puck.linearVelocity*=.18f;puck.angularVelocity*=.2f;}
    void Finish(){ended=true;message="МАТЧ ЗАВЕРШЁН";puck.linearVelocity=Vector3.zero;foreach(var p in players)p.vel=Vector3.zero;}
    void LateUpdate(){if(!Active)return;
        float alpha=Mathf.Clamp01((Time.time-Time.fixedTime)/Mathf.Max(.001f,Time.fixedDeltaTime));
        if(!paused&&!ended)foreach(var p in players){
            Vector3 face=Vector3.Slerp(p.prevFace,p.face,alpha);if(face.sqrMagnitude<.001f)face=p.face;
            p.root.transform.SetPositionAndRotation(Vector3.Lerp(p.prevPos,p.pos,alpha),Quaternion.LookRotation(face));
            float hold=shooting&&p==Human&&owner==selected?Mathf.Clamp01(shotHold/.85f):0;
            p.motion?.Pose(p.vel,face,p.root.transform.InverseTransformPoint(puck.position),hold,owner>=0&&p==players[owner],p.role==5,faceoff>0,Time.deltaTime);
        }
        Vector3 target=(Flat(puck.position)*.62f+Human.pos*.38f);target.x=Mathf.Clamp(target.x,-4f,4f);target.z=Mathf.Clamp(target.z,-14f,14f);
        camAt=Vector3.Lerp(camAt,target,1-Mathf.Exp(-Time.deltaTime*3.2f));cam.transform.position=camAt+new Vector3(0,23.0f,-24f);cam.transform.LookAt(camAt+new Vector3(0,0,5.5f));float aspect=(float)Screen.width/Mathf.Max(1,Screen.height);cam.fieldOfView=Mathf.Clamp(49+Mathf.Max(0,1.2f-aspect)*46,49,83);
        if(marker!=null)marker.transform.position=Human.pos+new Vector3(0,.026f,0);if(puckMarker!=null)puckMarker.transform.position=new Vector3(puck.position.x,.024f,puck.position.z);
    }
    GUIStyle Txt(int size, Color c, TextAnchor align=TextAnchor.MiddleCenter,bool bold=false){GUIStyle s=new GUIStyle(GUI.skin.label){font=font,fontSize=size,alignment=align,fontStyle=bold?FontStyle.Bold:FontStyle.Normal};s.normal.textColor=c;return s;}
    void Fill(Rect r,Color c){var prev=GUI.color;GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=prev;}
    void Label(Rect r,string s,int size,Color c, bool bold=false){GUI.Label(r,s,Txt(size,c,TextAnchor.MiddleCenter,bold));}
    void Button(Rect r,string s,Color c){Fill(r,c);Label(r,s,Mathf.Clamp((int)(Screen.height*.038f),13,28),white,true);}
    Rect Zone(float x,float y,float w,float h)=>new Rect(Screen.width*x,Screen.height*(1-y-h),Screen.width*w,Screen.height*h);
    void OnGUI(){
      if(!Active){
        if(!initializing&&initializationError==null)return;
        float sw=Screen.width,sh=Screen.height;int sz=Mathf.Clamp((int)(Mathf.Min(sw,sh)*.034f),15,28);
        Fill(new Rect(0,0,sw,sh),ui);Label(new Rect(0,sh*.30f,sw,sh*.12f),initializing?"ЗАГРУЗКА МАТЧА":"ОШИБКА ЗАПУСКА",sz+5,cyan,true);
        if(initializationError!=null){
            var errorStyle=Txt(sz,white);errorStyle.wordWrap=true;GUI.Label(new Rect(sw*.06f,sh*.44f,sw*.88f,sh*.16f),initializationError,errorStyle);
            Rect back=new Rect(sw*.20f,sh*.68f,sw*.60f,sh*.10f);Fill(back,cyan);
            if(GUI.Button(back,"ВЕРНУТЬСЯ В МЕНЮ",Txt(sz,ui,TextAnchor.MiddleCenter,true))){manager.ReturnFromMatch();End();}
        }return;
      }float w=Screen.width,h=Screen.height;int text=Mathf.Clamp((int)(h*.038f),13,28);float barH=h*.11f;Rect score=new Rect(w*.28f,8,w*.44f,barH);
      Fill(score,ui);if(logoA!=null)GUI.DrawTexture(new Rect(score.x+8,score.y+4,barH*.9f,barH*.9f),logoA,ScaleMode.ScaleToFit);if(logoB!=null)GUI.DrawTexture(new Rect(score.xMax-barH*.9f-8,score.y+4,barH*.9f,barH*.9f),logoB,ScaleMode.ScaleToFit);
      int clock=Mathf.Max(0,Mathf.CeilToInt((PeriodSeconds-elapsed)*10));string phase=ot?"ОТ":period+" П";
      Label(new Rect(w*.34f,8,w*.32f,barH*.58f),user.code+"  "+userGoals+" : "+oppGoals+"  "+opp.code,text+5,white,true);
      Label(new Rect(w*.34f,8+barH*.50f,w*.32f,barH*.46f),phase+"  •  "+(clock/60).ToString("00")+":"+(clock%60).ToString("00"),text-2,cyan,true);
      Fill(new Rect(12,12,w*.24f,h*.075f),ui);Label(new Rect(12,12,w*.24f,h*.075f),"#"+Human.player.number+"  "+Human.player.name,text-2,white,true);
      if(GUI.Button(new Rect(w*.87f,10,w*.12f,h*.09f),paused?"ИГРА":"ПАУЗА",Txt(text,white,TextAnchor.MiddleCenter,true)))paused=!paused;
      if(ended||paused){Fill(new Rect(w*.23f,h*.25f,w*.54f,h*.50f),ui);Label(new Rect(w*.25f,h*.27f,w*.50f,h*.09f),ended?"МАТЧ ЗАВЕРШЁН":"ПАУЗА",text+7,cyan,true);Label(new Rect(w*.25f,h*.37f,w*.50f,h*.10f),userGoals+" : "+oppGoals+"   •   БРОСКИ "+userShots+" : "+oppShots,text+5,white,true);
        Rect r=new Rect(w*.31f,h*.53f,w*.38f,h*.09f);Fill(r,cyan);if(GUI.Button(r,ended?"ЗАСЧИТАТЬ РЕЗУЛЬТАТ":"ПРОДОЛЖИТЬ",Txt(text,ui,TextAnchor.MiddleCenter,true))){if(ended){manager.CompletePlayableMatch(userGoals,oppGoals,ot);End();}else paused=false;}
        if(!ended){Rect quit=new Rect(w*.31f,h*.65f,w*.38f,h*.08f);Fill(quit,new Color(.23f,.3f,.4f));if(GUI.Button(quit,"ВЫЙТИ БЕЗ РЕЗУЛЬТАТА",Txt(text,white,TextAnchor.MiddleCenter,true))){manager.ReturnFromMatch();End();}}
        return;
      }
      Fill(new Rect(w*.33f,h*.14f,w*.34f,h*.07f),ui);Label(new Rect(w*.33f,h*.14f,w*.34f,h*.07f),message,text,goalBanner>0?cyan:white,true);
      // Actual touch input is handled independently of OnGUI, permitting simultaneous skating and passing.
      float size=h*.29f;Rect joyRect=new Rect(w*.05f,h*.64f,size,size);Fill(joyRect,new Color(.06f,.15f,.23f,.66f));Fill(new Rect(joyRect.center.x-14+move.x*size*.25f,joyRect.center.y-14-move.y*size*.25f,28,28),cyan);
      Label(new Rect(joyRect.x,joyRect.yMax-22,joyRect.width,21),"КАТАНИЕ",text-3,white);
      Button(Zone(.82f,.07f,.16f,.28f),owner==selected?"БРОСОК":"ОТБОР",new Color(.11f,.39f,.48f,.84f));
      Button(Zone(.63f,.06f,.16f,.17f),"ПАС",ui);Button(Zone(.63f,.27f,.16f,.17f),"ОТБОР",ui);Button(Zone(.82f,.48f,.16f,.13f),"СМЕНА",ui);
      if(shooting){Fill(new Rect(w*.82f,h*.62f,w*.16f,7),ui);Fill(new Rect(w*.82f,h*.62f,w*.16f*Mathf.Clamp01(shotHold/1.1f),7),cyan);}
    }
    void End(){Active=false;if(puck!=null)puck.isKinematic=false;foreach(var p in players)if(p!=null&&p.root!=null)Destroy(p.root);Destroy(marker);Destroy(puckMarker);Destroy(this);}
}
