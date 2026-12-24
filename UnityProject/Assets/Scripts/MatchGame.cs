using UnityEngine;
using System;
using System.Linq;
using System.Collections.Generic;

/// <summary>Real-time hockey, 5 skaters and a goalie per side. SI units, fixed-step puck physics.</summary>
public sealed class MatchGame : MonoBehaviour
{
    const float HalfW=12.65f, HalfL=29.5f, Goal=IceLab.goalZ;
    const float PeriodSeconds=120f;
    float PeriodLength=>ot?30f:PeriodSeconds;
    public bool Active {get;private set;}
    sealed class Skater
    {
        public GameObject root; public ClubManager.Player player; public int side,role; public Vector3 pos,vel,face;
        public HockeyMotion motion; public Vector3 prevPos,prevFace,releaseTarget; public float cool,releaseTime,releaseSpeed,releaseLift,energy=1f,hitLock; public int pendingAction; public float penalty;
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
    float elapsed,faceoff,releaseLock,aiTimer,shotHold,pauseTimer,goalBanner,prevZ,whistleTimer;
    float[] possessionTime=new float[2];
    int[] saves=new int[2],hits=new int[2],offsides=new int[2],icings=new int[2],faceWins=new int[2],penalties=new int[2];
    Vector3 pauseVelocity,pauseSpin;
    Vector3 faceSpot,ruleSpot,previousPuck;
    int icingSide=-1,delayedOffside=-1,saveAttempt=-1,faceInput=-1,camMode=0;
    bool faceTap,periodBreak;
    float intermission,faceDrop;
    string lastWhistle="", periodSummary="";
    Texture2D roundTex;
    readonly Color[] mapColors={new Color(.24f,.81f,.94f),new Color(.95f,.39f,.32f)};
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
        marker=TryMarker("Selected player marker",12.8f,new Color(.12f,.85f,.91f));
        puckMarker=TryMarker("Puck visibility marker",4.8f,new Color(.13f,.27f,.39f));
        Active=true; Debug.Log("MATCH READY: 12 skaters positioned; ICE FACEOFF V4 MATCH SYSTEM");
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
    void ResetFaceoff(){SetFaceoff(Vector3.zero);}
    void SetFaceoff(Vector3 spot)
    {
        // Actual rink marks: neutral-zone dots ±6.2 x ±6 m, end-zone circles ±6.2 x ±20 m.
        faceSpot=spot;owner=-1;passTarget=-1;lastTouch=-1;releaseLock=.6f;faceoff=2.1f;faceDrop=2.1f;faceInput=-1;
        selected=players[0].penalty>0?1:0;move=Vector2.zero;shooting=false;aimFinger=-1;shotFinger=-1;faceTap=false;
        icingSide=-1;delayedOffside=-1;saveAttempt=-1;whistleTimer=0;
        SetPuckCarry(false);puck.position=spot+Vector3.up*.08f;puck.linearVelocity=Vector3.zero;puck.angularVelocity=Vector3.zero;prevZ=spot.z;previousPuck=puck.position;
        for(int i=0;i<players.Length;i++){
            var p=players[i];int d=Dir(p.side);float lane=p.role==1||p.role==3?-1:1;
            if(p.role==5)p.pos=new Vector3(0,0,-d*25.5f);
            else if(p.role==0||p.role==1&&players[p.side*6].penalty>0)p.pos=spot-new Vector3(0,0,d*1.0f);
            else if(p.role<3)p.pos=spot+new Vector3(lane*3.4f,0,-d*2.3f);
            else p.pos=spot+new Vector3(lane*3.7f,0,-d*6.6f);
            p.pos.x=Mathf.Clamp(p.pos.x,-12,12);p.pos.z=Mathf.Clamp(p.pos.z,-25,25);
            if(p.penalty>0){p.pos=Bench(p.side);p.root.SetActive(false);}
            p.vel=Vector3.zero;p.face=p.role==5?Flat(spot-p.pos).normalized:Vector3.forward*d;
            if(p.face.sqrMagnitude<.01f)p.face=Vector3.forward*d;
            p.prevPos=p.pos;p.prevFace=p.face;p.root.transform.SetPositionAndRotation(p.pos,Quaternion.LookRotation(p.face));
            p.cool=0;p.pendingAction=0;p.releaseTime=0;p.motion?.Reset();
        }
        message="ВБРАСЫВАНИЕ";
    }
    void FaceoffDrop(){
        int homeCenter=players[0].penalty>0?1:0,awayCenter=players[6].penalty>0?7:6;
        float strength=.46f+(players[homeCenter].player.rating-players[awayCenter].player.rating)*.007f;
        if(faceTap)strength+=.30f;
        else if(faceInput==0)strength-=.16f;
        else strength-=.18f;
        bool home=UnityEngine.Random.value<Mathf.Clamp(strength,.12f,.88f);
        int side=home?0:1;int center=home?homeCenter:awayCenter;int wing=side*6+(UnityEngine.Random.value<.5f?1:2);if(wing==center||players[wing].penalty>0){for(int j=side*6;j<side*6+5;j++)if(j!=center&&players[j].penalty<=0){wing=j;break;}}
        faceWins[side]++;lastTouch=center;players[center].motion?.Trigger(2);
        Vector3 dir=Flat(players[wing].pos-faceSpot).normalized;
        puck.position=faceSpot+Vector3.up*.06f;puck.linearVelocity=dir*8.4f;puck.angularVelocity=Vector3.up*12;
        passTarget=wing;releaseLock=.12f;message=home?"ВБРАСЫВАНИЕ ВЫИГРАНО":"ВБРАСЫВАНИЕ ПРОИГРАНО";
    }
    void StopPlay(string reason,Vector3 spot){
        if(whistleTimer>0||goalBanner>0)return;
        lastWhistle=reason;message=reason;ruleSpot=spot;whistleTimer=1.6f;move=Vector2.zero;shooting=false;aimFinger=shotFinger=-1;
        owner=-1;passTarget=-1;icingSide=-1;delayedOffside=-1;
        SetPuckCarry(false);puck.linearVelocity=Vector3.zero;puck.angularVelocity=Vector3.zero;
        foreach(var p in players){p.vel=Vector3.zero;p.pendingAction=0;p.prevPos=p.pos;p.prevFace=p.face;}
    }
    Vector3 EndDot(int side,float x)=>new Vector3(x<0?-6.2f:6.2f,0,-Dir(side)*20f);
    Vector3 NeutralDot(int side,float x)=>new Vector3(x<0?-6.2f:6.2f,0,Dir(side)*6f);
    int TeamOfTouch()=>owner>=0?players[owner].side:lastTouch>=0?players[lastTouch].side:-1;
    bool TeammateAhead(int side,int except){
        int d=Dir(side);
        for(int i=side*6;i<side*6+5;i++)if(i!=except&&players[i].penalty<=0&&players[i].pos.z*d>7.82f)return true;
        return false;
    }
    bool Rules(Vector3 old,Vector3 now){
        int team=TeamOfTouch();
        if(delayedOffside>=0){
            if(now.z*Dir(delayedOffside)<7.45f||!TeammateAhead(delayedOffside,-1))delayedOffside=-1;
            else if(owner>=0&&players[owner].side==delayedOffside){
                int s=delayedOffside;offsides[s]++;StopPlay("ВНЕ ИГРЫ",NeutralDot(s,now.x));return true;
            }
        }
        if(team>=0){
            int d=Dir(team);
            if(old.z*d<=7.5f&&now.z*d>7.5f&&TeammateAhead(team,owner)){
                if(owner>=0){offsides[team]++;StopPlay("ВНЕ ИГРЫ",NeutralDot(team,now.x));return true;}
                delayedOffside=team;message="ОТЛОЖЕННЫЙ ОФСАЙД";
            }
        }
        if(icingSide>=0&&owner<0){
            int d=Dir(icingSide);
            if(old.z*d<Goal&&now.z*d>=Goal&&Mathf.Abs(now.x)>1.08f){
                int side=icingSide;
                // Hybrid-style race: if attacking player is clearly first at the line, play continues.
                float attacker=Dist(players[Nearest(now,side)].pos,now);
                float defender=Dist(players[Nearest(now,1-side)].pos,now);
                icingSide=-1;
                if(defender<=attacker+.65f){icings[side]++;StopPlay("ПРОБРОС",EndDot(side,now.x));return true;}
            }
        }
        return false;
    }
    void SetPuckCarry(bool carry){
        if(puck==null||puck.isKinematic==carry)return;
        if(carry){puck.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;puck.isKinematic=true;}
        else{puck.isKinematic=false;puck.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;}
    }
    void Acquire(int i){
        owner=i;lastTouch=i;passTarget=-1;icingSide=-1;saveAttempt=-1;
        if(players[i].side==0)selected=i;players[i].cool=.22f;
        SetPuckCarry(true);message="ВЛАДЕНИЕ";
    }
    void CancelPossession(){
        owner=-1;SetPuckCarry(false);icingSide=-1;saveAttempt=-1;
    }
    void PauseMatch(){
        paused=!paused;
        if(paused){pauseVelocity=puck.linearVelocity;pauseSpin=puck.angularVelocity;SetPuckCarry(true);move=Vector2.zero;shooting=false;}
        else if(owner<0){SetPuckCarry(false);puck.linearVelocity=pauseVelocity;puck.angularVelocity=pauseSpin;}
    }
    Vector3 Bench(int side)=>new Vector3(side==0?-12.1f:12.1f,0,-Dir(side)*1.0f);
    bool ShortHanded(int side)=>players.Any(p=>p!=null&&p.side==side&&p.penalty>0);
    void Penalty(int i,string reason){
        Skater p=players[i];if(p.role==5||p.penalty>0||ShortHanded(p.side))return;
        p.penalty=12f;penalties[p.side]++;p.root.SetActive(false);p.pos=Bench(p.side);p.prevPos=p.pos;p.vel=Vector3.zero;p.pendingAction=0;
        if(i==selected)selected=Nearest(puck.position,0);
        StopPlay(reason+"  •  2 МИН",EndDot(p.side,puck.position.x));
    }
    void ClearMinor(int side){
        for(int i=side*6;i<side*6+5;i++)if(players[i].penalty>0){players[i].penalty=0;players[i].pos=Bench(side);players[i].prevPos=players[i].pos;players[i].root.SetActive(true);break;}
    }
    void Update()
    {
        if(!Active)return;
        if(Input.GetKeyDown(KeyCode.Escape)&&!ended&&!periodBreak)PauseMatch();
        if(ended||paused||periodBreak||whistleTimer>0||goalBanner>0){move=Vector2.zero;return;}
        if(faceoff>0){
            bool tap=Input.GetKeyDown(KeyCode.Space)||Input.GetKeyDown(KeyCode.F);
            for(int i=0;i<Input.touchCount;i++){var touch=Input.GetTouch(i);if(touch.phase==TouchPhase.Began&&touch.position.x>Screen.width*.55f)tap=true;}
            if(tap&&faceInput<0){faceInput=0;faceTap=faceoff<=.44f;}
            return;
        }
        if(Input.touchCount==0){
            move=new Vector2((Input.GetKey(KeyCode.D)||Input.GetKey(KeyCode.RightArrow)?1:0)-(Input.GetKey(KeyCode.A)||Input.GetKey(KeyCode.LeftArrow)?1:0),(Input.GetKey(KeyCode.W)||Input.GetKey(KeyCode.UpArrow)?1:0)-(Input.GetKey(KeyCode.S)||Input.GetKey(KeyCode.DownArrow)?1:0)); if(move.sqrMagnitude>1)move.Normalize();
            if(Input.GetKeyDown(KeyCode.Space)){shooting=true;shotHold=0;}
            if(Input.GetKeyUp(KeyCode.Space)&&shooting){shootRequested=true;shooting=false;}
            if(Input.GetKeyDown(KeyCode.F))passRequested=true;
            if(Input.GetKeyDown(KeyCode.Q))pokeRequested=true;
            if(Input.GetKeyDown(KeyCode.E))switchRequested=true;
            if(Input.GetKeyDown(KeyCode.C))camMode=(camMode+1)%3;
        }
        else{
            for(int i=0;i<Input.touchCount;i++){
                Touch t=Input.GetTouch(i); Vector2 p=new Vector2(t.position.x/Screen.width,t.position.y/Screen.height);
                if(t.phase==TouchPhase.Began){
                    if(p.x<.48f && p.y<.57f){if(aimFinger<0){aimFinger=t.fingerId;joy=t.position;}}
                    else if(p.x>.80f&&p.y>=.06f&&p.y<.44f){shotFinger=t.fingerId;shooting=true;shotHold=0;}
                    else if(p.x>.58f&&p.x<=.80f&&p.y<.26f)passRequested=true;
                    else if(p.x>.58f&&p.x<=.80f&&p.y>=.26f&&p.y<.45f)pokeRequested=true;
                    else if(p.x>.80f&&p.y>=.45f&&p.y<.62f)switchRequested=true;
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
        if(periodBreak){return;}
        if(whistleTimer>0){whistleTimer-=dt;if(whistleTimer<=0)SetFaceoff(ruleSpot);return;}
        if(faceoff>0){foreach(var sk in players){sk.prevPos=sk.pos;sk.prevFace=sk.face;}faceoff-=dt;if(faceoff<=0)FaceoffDrop();return;}
        if(goalBanner>0){foreach(var sk in players){sk.prevPos=sk.pos;sk.prevFace=sk.face;}goalBanner-=dt;if(goalBanner<=0){if(ot){Finish();return;}ResetFaceoff();}return;}
        elapsed+=dt;
        if(owner>=0)possessionTime[players[owner].side]+=dt;
        if(elapsed>=PeriodLength){
            if(period<3){periodBreak=true;periodSummary=period+" ПЕРИОД ЗАВЕРШЁН";SetPuckCarry(true);return;}
            if(userGoals!=oppGoals){Finish();return;}
            if(ot){Shootout();return;}
            ot=true;periodBreak=true;periodSummary="ОВЕРТАЙМ";SetPuckCarry(true);return;
        }
        releaseLock=Mathf.Max(0,releaseLock-dt);aiTimer-=dt;
        Vector3 pp=puck.position;Vector3 focus=owner>=0?players[owner].pos:Flat(pp);
        int chaseHome=Nearest(focus,0),chaseAway=Nearest(focus,1);
        for(int i=0;i<players.Length;i++){
            Skater p=players[i];p.prevPos=p.pos;p.prevFace=p.face;p.cool=Mathf.Max(0,p.cool-dt);p.hitLock=Mathf.Max(0,p.hitLock-dt);
            p.energy=Mathf.Clamp01(p.energy+dt*(p.vel.magnitude>6.8f?-.012f:.018f));
            if(p.penalty>0){p.penalty=Mathf.Max(0,p.penalty-dt);if(p.penalty>0)continue;p.pos=Bench(p.side);p.prevPos=p.pos;p.root.SetActive(true);p.cool=.28f;}
            if(p.pendingAction!=0){
                if(owner!=i){p.pendingAction=0;}
                else {p.releaseTime-=dt;if(p.releaseTime<=0){
                    int kind=p.pendingAction;p.pendingAction=0;Release(i,p.releaseTarget,p.releaseSpeed,p.releaseLift,kind);
                    if(kind==1){if(p.side==0)userShots++;else oppShots++;message="БРОСОК";}else message="ПЕРЕДАЧА";
                }}
            }
            Vector3 desire=Vector3.zero;float speed=(8.1f+(p.player.rating-75)*.045f)*Mathf.Lerp(.79f,1f,p.energy);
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
                else if(chasing&&!own){
                    float lead=owner>=0?.28f:Mathf.Clamp(Dist(p.pos,focus)/Mathf.Max(6,puck.linearVelocity.magnitude),.08f,.42f);
                    target=focus+Flat(owner>=0?players[owner].vel:puck.linearVelocity)*lead;
                }
                else {
                    float z;
                    float lane=(p.role==1||p.role==3)?-1:(p.role==2||p.role==4)?1:0;
                    if(p.role<3){z=own?focus.z+dir*(p.role==0?3.0f:5.2f):focus.z-dir*(p.role==0?3f:4.4f);}
                    else z=focus.z-dir*(own?9.5f:7.5f);
                    float x=lane*(p.role<3?6.7f:5.3f)+focus.x*.26f;
                    // Stay onside during the breakout and maintain a compact defensive box.
                    if(own&&focus.z*dir<7.75f&&z*dir>7.12f)z=dir*7.12f;
                    if(delayedOffside==p.side)z=dir*6.35f;
                    if(!own&&owner>=0){Vector3 ownGoal=GoalFor(1-p.side);x=Mathf.Lerp(x,Mathf.Clamp(focus.x,-7,7),.20f);z=Mathf.Lerp(z,ownGoal.z,.11f);}
                    target=new Vector3(x,0,Mathf.Clamp(z,-24.7f,24.7f));
                }
                Vector3 delta=Flat(target-p.pos); desire=delta.normalized*Mathf.Min(speed,delta.magnitude*2.0f);
                if(!own&&owner>=0&&p.cool<=0&&Dist(p.pos,players[owner].pos)<1.3f&&players[owner].side!=p.side)Poke(i,false);
            }
            if(whistleTimer>0)return;
            Skate(p,desire,dt,i==selected);
        }
        // Physical body separation; no teleport overlaps. Momentum stays continuous.
        for(int i=0;i<players.Length;i++)for(int j=i+1;j<players.Length;j++){
            var a=players[i];var b=players[j];if(a.role==5||b.role==5||a.penalty>0||b.penalty>0)continue;Vector3 d=Flat(a.pos-b.pos);float len=d.magnitude;
            if(len<.76f){Vector3 n=len>.001f?d/len:Vector3.right;float corr=(.76f-len)*.5f;a.pos+=n*corr;b.pos-=n*corr;
                float relative=Vector3.Dot(a.vel-b.vel,n);if(relative<0){a.vel-=n*relative*.38f;b.vel+=n*relative*.38f;
                    if(a.side!=b.side&&relative<-3.2f&&a.hitLock<=0&&b.hitLock<=0&&(owner==i||owner==j)){
                        int tackler=owner==i?j:i;int victim=owner;hits[players[tackler].side]++;
                        a.hitLock=b.hitLock=.8f;players[victim].cool=.45f;players[tackler].motion?.Trigger(3);
                        Vector3 loose=players[victim].pos+players[victim].face*.54f;CancelPossession();
                        puck.position=loose+Vector3.up*.07f;puck.linearVelocity=(players[victim].vel+players[tackler].vel)*.36f;
                        lastTouch=tackler;releaseLock=.22f;message="СИЛОВОЙ ПРИЁМ";
                    }
                }}
        }
        // Visual poses are updated at render cadence in LateUpdate; physics remains fixed-step.
        if(owner>=0){Skater p=players[owner];Vector3 ahead=p.face*.83f+Vector3.Cross(Vector3.up,p.face)*.25f;
            SetPuckCarry(true);
            Vector3 blade=p.pos+ahead+Vector3.up*.035f;
            blade=RinkClamp(blade,.11f);puck.MovePosition(blade);}
        else{
            // Physical puck remains independently simulated until a stick can settle it.
            if(saveAttempt>=0&&Dist(players[saveAttempt].pos,pp)>2.8f)saveAttempt=-1;
            if(releaseLock<=0 && pp.y<.34f){int best=-1;float closest=1.14f;
              for(int i=0;i<players.Length;i++){var p=players[i];if(p.role==5||p.cool>0||p.penalty>0)continue;float d=Dist(p.pos,pp);float limit=i==passTarget?1.25f:1.04f;if(d<Mathf.Min(closest,limit)&&puck.linearVelocity.magnitude< (i==passTarget?22f:12.5f)){closest=d;best=i;}}
              if(best>=0)Acquire(best);
            }
            // Goalie pad/blocker contact, save probability responds to positioning and skill.
            for(int side=0;side<2;side++){
                int i=side*6+5;Skater g=players[i];if(owner>=0||saveAttempt==i||lastTouch==i&&releaseLock>0)continue;
                Vector3 diff=pp-g.pos;
                if(Mathf.Abs(diff.z)<.95f&&Mathf.Abs(diff.x)<.73f&&pp.y<1.22f&&puck.linearVelocity.z*Dir(side)<-.1f){
                    saveAttempt=i;float quality=Mathf.Clamp01((g.player.rating-65)/48f+.42f);float danger=Mathf.Abs(diff.x)/.73f;
                    quality*=Mathf.Lerp(1.1f,.83f,Mathf.Clamp01(puck.linearVelocity.magnitude/42f));
                    if(UnityEngine.Random.value<quality*(1-danger*.42f)){saves[side]++;icingSide=-1;g.motion?.Trigger(4);lastTouch=i;
                        if(puck.linearVelocity.magnitude<18f&&Mathf.Abs(diff.x)<.42f){
                            puck.position=g.pos+Vector3.up*.08f;StopPlay("ВРАТАРЬ НАКРЫЛ ШАЙБУ",EndDot(side,pp.x));return;
                        }
                        puck.linearVelocity=new Vector3(Mathf.Sign(diff.x==0?.1f:diff.x)*5.8f,.25f,Dir(side)*12.8f);releaseLock=.38f;message="СЕЙВ";}
                }
            }
        }
        pp=owner>=0?players[owner].pos+players[owner].face*.83f:puck.position;
        if(Rules(previousPuck,pp)){previousPuck=pp;prevZ=pp.z;return;}
        if(owner<0){
           int gd=prevZ<Goal&&pp.z>=Goal?1:prevZ>-Goal&&pp.z<=-Goal?-1:0;
           if(gd!=0&&Mathf.Abs(pp.z-previousPuck.z)>.00001f){
               float k=Mathf.Clamp01((gd*Goal-previousPuck.z)/(pp.z-previousPuck.z));
               Vector3 crossing=Vector3.Lerp(previousPuck,pp,k);
               if(crossing.y<1.19f&&Mathf.Abs(crossing.x)<.865f){
                   int scoringSide=gd>0?0:1;
                   if(delayedOffside==scoringSide){offsides[scoringSide]++;StopPlay("ГОЛ ОТМЕНЁН • ВНЕ ИГРЫ",NeutralDot(scoringSide,crossing.x));return;}
                   if(gd>0)userGoals++;else oppGoals++;GoalScored(gd>0);
               }
           }
        }
        prevZ=pp.z;previousPuck=pp;
        if(pp.y<-2||Mathf.Abs(pp.x)>15||Mathf.Abs(pp.z)>33){StopPlay("ШАЙБА ВНЕ ПЛОЩАДКИ",new Vector3(pp.x<0?-6.2f:6.2f,0,Mathf.Abs(pp.z)>15?Mathf.Sign(pp.z)*20f:Mathf.Sign(pp.z)*6f));}
    }
    static Vector3 RinkClamp(Vector3 p,float inset){
        float xx=Mathf.Abs(p.x),zz=Mathf.Abs(p.z);
        float radius=7-inset;
        if(xx>6&&zz>23){Vector2 d=new Vector2(xx-6,zz-23);d=Vector2.ClampMagnitude(d,radius);p.x=Mathf.Sign(p.x)*(6+d.x);p.z=Mathf.Sign(p.z)*(23+d.y);}
        p.x=Mathf.Clamp(p.x,-13+inset,13-inset);p.z=Mathf.Clamp(p.z,-30+inset,30-inset);return p;
    }
    void Skate(Skater p,Vector3 desired,float dt,bool human)
    {
        // Acceleration limited by edge push, glide and reversal braking; turns are rate-limited.
        Vector3 v=p.vel;bool moving=desired.sqrMagnitude>.02f;float speed=v.magnitude;
        Vector3 change=desired-v;float dot=moving&&speed>.2f?Vector3.Dot(desired.normalized,v.normalized):1;
        float accel=!moving?2.2f:dot<-.22f?8.5f:Mathf.Lerp(6.2f,3.3f,Mathf.Clamp01(speed/9f));
        v=Vector3.MoveTowards(v,desired,accel*dt);p.vel=Vector3.ClampMagnitude(v,9.4f);p.pos+=p.vel*dt;
        Vector3 old=p.pos;p.pos=RinkClamp(p.pos,.38f);
        if((p.pos-old).sqrMagnitude>.000001f){Vector3 normal=(old-p.pos).normalized;float outward=Vector3.Dot(p.vel,normal);if(outward>0)p.vel-=normal*outward*.9f;}
        if(Mathf.Abs(p.pos.x)>HalfW-.01f)p.vel.x*=.4f;if(Mathf.Abs(p.pos.z)>HalfL-.01f)p.vel.z*=.4f;
        Vector3 face= moving?desired.normalized:p.vel.sqrMagnitude>.1f?p.vel.normalized:p.face;
        if(face.sqrMagnitude>.01f)p.face=Vector3.RotateTowards(p.face,face,Mathf.Lerp(5.6f,2.5f,Mathf.Clamp01(speed/9f))*dt,0).normalized;
    }
    void GuardGoal(Skater g,Vector3 point,float dt){int dir=Dir(g.side);float ownZ=-dir*Goal;float deep=1.1f;
        Vector3 pv=puck.linearVelocity;float travel=ownZ+dir*1.0f-point.z;
        float intercept=(Mathf.Abs(pv.z)>.4f)?travel/pv.z:-1;
        float predicted=intercept>0&&intercept<.75f?point.x+pv.x*intercept:point.x;
        float x=Mathf.Clamp(predicted*.35f,-.77f,.77f); if(Mathf.Abs(point.z-ownZ)<10&&Mathf.Abs(point.x)<6){x=Mathf.Clamp(predicted*.76f,-.92f,.92f);deep=1.55f;}
        Vector3 wanted=new Vector3(x,0,ownZ+dir*deep);Vector3 old=g.pos;g.pos=Vector3.MoveTowards(g.pos,wanted,3.8f*dt);g.vel=(g.pos-old)/dt;
        Vector3 f=Flat(point-g.pos);if(f.sqrMagnitude>.2f)g.face=Vector3.RotateTowards(g.face,f.normalized,7*dt,0).normalized;
    }
    int Nearest(Vector3 point,int side){int start=side*6,b=start;float d=float.PositiveInfinity;for(int i=start;i<start+5;i++){if(players[i].penalty>0)continue;float q=Dist(players[i].pos,point);if(q<d){d=q;b=i;}}return b;} // replaced below to avoid changing loop bound
    void SwitchPlayer(){if(owner>=0&&players[owner].side==0){selected=owner;return;}int best=-1;float dist=float.MaxValue;for(int i=0;i<5;i++){if(i==selected||players[i].penalty>0)continue;float d=Dist(players[i].pos,puck.position);if(d<dist){dist=d;best=i;}}if(best>=0)selected=best;}
    void Release(int i,Vector3 target,float speed,float lift,int kind){
        Skater p=players[i];Vector3 contact=p.pos+p.face*.83f+Vector3.Cross(Vector3.up,p.face)*.25f;
        Vector3 dir=Flat(target-contact).normalized;if(dir.sqrMagnitude<.1f)dir=p.face;
        CancelPossession();lastTouch=i;p.cool=.50f;releaseLock=.17f;
        puck.position=contact+Vector3.up*.065f;puck.linearVelocity=dir*speed+Vector3.up*lift+Flat(p.vel)*.18f;
        puck.angularVelocity=new Vector3(0,18,0);
        if(!ShortHanded(p.side)&&contact.z*Dir(p.side)<-.16f&&dir.z*Dir(p.side)>.65f)icingSide=p.side;
    }
    void Shoot(int i,float power,bool human){
        if(owner!=i||players[i].pendingAction!=0)return;Skater p=players[i];p.motion?.Trigger(1);int dir=Dir(p.side);float x=human?Mathf.Clamp(move.x*.72f,-.78f,.78f):UnityEngine.Random.Range(-.72f,.72f);
        if(human&&Mathf.Abs(move.x)<.12f)x=-Mathf.Sign(players[(1-p.side)*6+5].pos.x+.01f)*.52f;
        passTarget=-1;p.pendingAction=1;p.releaseTime=.14f;p.releaseTarget=new Vector3(x,0,dir*(Goal+.12f));p.releaseSpeed=power;p.releaseLift=Mathf.Lerp(.02f,1.1f,(power-22f)/17f);p.cool=.65f;message="ЗАМАХ";
    }
    void Pass(int i,bool human){
        if(owner!=i||players[i].pendingAction!=0)return;Skater p=players[i];int best=-1;float score=-9999;int start=p.side*6;
        Vector3 aim=human&&move.sqrMagnitude>.12f?new Vector3(move.x,0,move.y).normalized:Vector3.forward*Dir(p.side);
        for(int j=start;j<start+5;j++){if(j==i||players[j].penalty>0)continue;Vector3 dif=Flat(players[j].pos-p.pos);float d=dif.magnitude;if(d<1.8f)continue;float prog=Vector3.Dot(dif.normalized,aim)*6f-d*.14f;foreach(var guard in players)if(guard.side!=p.side&&guard.role!=5){float lane=Dist(guard.pos,p.pos+dif*Mathf.Clamp01(Vector3.Dot(Flat(guard.pos-p.pos),dif)/Mathf.Max(.1f,dif.sqrMagnitude)));if(lane<1.1f)prog-=1.4f;}if(prog>score){score=prog;best=j;}}
        if(best<0)return;p.motion?.Trigger(2);passTarget=best;Vector3 target=players[best].pos+players[best].vel*.32f;float speed=Mathf.Clamp(Dist(p.pos,target)*1.55f,11f,23f);p.pendingAction=2;p.releaseTime=.09f;p.releaseTarget=target;p.releaseSpeed=speed;p.releaseLift=0;p.cool=.42f;message="ПАС";
    }
    void Poke(int i,bool human){Skater p=players[i];if(p.cool>0||p.penalty>0)return;p.cool=human?.42f:.85f;p.motion?.Trigger(3);
        if(human&&owner>=0&&players[owner].side!=p.side&&Dist(players[owner].pos,p.pos)>1.85f){
            // Poke into a nearby opponent away from the puck is interference, not a free steal.
            int other=Nearest(p.pos,1-p.side);
            if(other!=owner&&Dist(players[other].pos,p.pos)<.83f&&p.vel.magnitude>4.4f&&!ShortHanded(p.side)){Penalty(i,"БЛОКИРОВКА");return;}
        }
        if(owner>=0&&players[owner].side!=p.side&&Dist(players[owner].pos,p.pos)<(human?1.85f:1.30f)){
           int old=owner;Vector3 d=Flat(puck.position-players[old].pos);CancelPossession();players[old].cool=.75f;passTarget=-1;lastTouch=i;releaseLock=.14f;puck.linearVelocity=d.normalized*6f+p.vel*.35f; message="ОТБОР";
        }else if(owner<0&&Dist(p.pos,puck.position)<1.32f){Acquire(i);message="ПОДБОР";}
    }
    void GoalScored(bool home){message=home?"ГОООЛ!":"ГОЛ СОПЕРНИКА";goalBanner=2.4f;if(ShortHanded(home?1:0)&&!ShortHanded(home?0:1))ClearMinor(home?1:0);CancelPossession();puck.linearVelocity*=.18f;puck.angularVelocity*=.2f;}
    void Finish(){ended=true;CancelPossession();message="МАТЧ ЗАВЕРШЁН";puck.linearVelocity=Vector3.zero;SetPuckCarry(true);foreach(var p in players)p.vel=Vector3.zero;}
    void Shootout(){
        // Resolve a tied shortened overtime using a rating-weighted shootout result.
        float home=Mathf.Clamp01(.5f+(user.attack-opp.goalie-opp.attack+user.goalie)*.009f);
        if(UnityEngine.Random.value<home)userGoals++;else oppGoals++;
        lastWhistle="ПОБЕДА ПО БУЛЛИТАМ";Finish();
    }
    void LateUpdate(){if(!Active)return;
        float alpha=Mathf.Clamp01((Time.time-Time.fixedTime)/Mathf.Max(.001f,Time.fixedDeltaTime));
        if(!paused&&!ended&&!periodBreak)foreach(var p in players){
            if(p.penalty>0)continue;
            Vector3 face=Vector3.Slerp(p.prevFace,p.face,alpha);if(face.sqrMagnitude<.001f)face=p.face;
            p.root.transform.SetPositionAndRotation(Vector3.Lerp(p.prevPos,p.pos,alpha),Quaternion.LookRotation(face));
            float hold=shooting&&p==Human&&owner==selected?Mathf.Clamp01(shotHold/.85f):0;
            p.motion?.Pose(p.vel,face,p.root.transform.InverseTransformPoint(puck.position),hold,owner>=0&&p==players[owner],p.role==5,faceoff>0,Time.deltaTime);
        }
        Vector3 target=(Flat(puck.position)*.62f+Human.pos*.38f);target.x=Mathf.Clamp(target.x,-4f,4f);target.z=Mathf.Clamp(target.z,-14f,14f);
        if(faceoff>0||whistleTimer>0)target=faceoff>0?faceSpot:ruleSpot;
        if(goalBanner>0)target=new Vector3(0,0,Mathf.Sign(prevZ)*24);
        camAt=Vector3.Lerp(camAt,target,1-Mathf.Exp(-Time.deltaTime*3.2f));
        Vector3 offset=goalBanner>0?new Vector3(9,8,-Mathf.Sign(prevZ)*13):camMode==1?new Vector3(0,30,-18):camMode==2?new Vector3(18,16,-23):new Vector3(0,23,-24);
        Vector3 camGoal=camAt+offset;
        cam.transform.position=Vector3.Lerp(cam.transform.position,camGoal,1-Mathf.Exp(-Time.deltaTime*5.5f));
        Quaternion aim=Quaternion.LookRotation(camAt+new Vector3(0,0,goalBanner>0?Mathf.Sign(prevZ)*2.5f:camMode==2?2.5f:5.5f)-cam.transform.position);
        cam.transform.rotation=Quaternion.Slerp(cam.transform.rotation,aim,1-Mathf.Exp(-Time.deltaTime*6f));
        float aspect=(float)Screen.width/Mathf.Max(1,Screen.height);float fov=camMode==1?54:camMode==2?51:49;
        cam.fieldOfView=Mathf.Clamp(fov+Mathf.Max(0,1.2f-aspect)*40,fov,83);
        if(marker!=null)marker.transform.position=Human.pos+new Vector3(0,.026f,0);if(puckMarker!=null)puckMarker.transform.position=new Vector3(puck.position.x,.024f,puck.position.z);
    }
    GUIStyle Txt(int size, Color c, TextAnchor align=TextAnchor.MiddleCenter,bool bold=false){GUIStyle s=new GUIStyle(GUI.skin.label){font=font,fontSize=size,alignment=align,fontStyle=bold?FontStyle.Bold:FontStyle.Normal};s.normal.textColor=c;return s;}
    void Fill(Rect r,Color c){var prev=GUI.color;GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=prev;}
    void Label(Rect r,string s,int size,Color c, bool bold=false){GUI.Label(r,s,Txt(size,c,TextAnchor.MiddleCenter,bold));}
    Texture2D Disc(){
        if(roundTex!=null)return roundTex;
        int dim=96;roundTex=new Texture2D(dim,dim,TextureFormat.RGBA32,false);
        var pix=new Color[dim*dim];for(int y=0;y<dim;y++)for(int x=0;x<dim;x++){float d=Vector2.Distance(new Vector2(x,y),new Vector2(47.5f,47.5f))/47f;pix[y*dim+x]=new Color(1,1,1,Mathf.Clamp01((1-d)*45));}
        roundTex.SetPixels(pix);roundTex.Apply();return roundTex;
    }
    void Circle(Rect r,Color c){Color old=GUI.color;GUI.color=c;GUI.DrawTexture(r,Disc(),ScaleMode.StretchToFill,true);GUI.color=old;}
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
      }float w=Screen.width,h=Screen.height;int text=Mathf.Clamp((int)(Mathf.Min(w,h)*.039f),13,28);float barH=Mathf.Min(h*.11f,w*.16f);Rect score=new Rect(w*.27f,8,w*.46f,barH);
      Fill(score,ui);if(logoA!=null)GUI.DrawTexture(new Rect(score.x+8,score.y+4,barH*.9f,barH*.9f),logoA,ScaleMode.ScaleToFit);if(logoB!=null)GUI.DrawTexture(new Rect(score.xMax-barH*.9f-8,score.y+4,barH*.9f,barH*.9f),logoB,ScaleMode.ScaleToFit);
      int clock=Mathf.Max(0,Mathf.CeilToInt((PeriodLength-elapsed)*10));string phase=ot?"ОТ":period+" П";
      Label(new Rect(w*.34f,8,w*.32f,barH*.58f),user.code+"  "+userGoals+" : "+oppGoals+"  "+opp.code,text+5,white,true);
      Label(new Rect(w*.34f,8+barH*.50f,w*.32f,barH*.46f),phase+"  •  "+(clock/60).ToString("00")+":"+(clock%60).ToString("00"),text-2,cyan,true);
      Fill(new Rect(12,12,w*.24f,h*.075f),ui);Label(new Rect(12,12,w*.24f,h*.075f),"#"+Human.player.number+"  "+Human.player.name,text-2,white,true);
      if(GUI.Button(new Rect(w*.84f,10,w*.15f,barH*.60f),paused?"ИГРА":"II",Txt(text,white,TextAnchor.MiddleCenter,true))&&!periodBreak&&!ended)PauseMatch();
      if(GUI.Button(new Rect(w*.84f,barH*.70f,w*.15f,barH*.50f),"КАМ "+(camMode+1),Txt(text-2,white,TextAnchor.MiddleCenter,true)))camMode=(camMode+1)%3;
      float energy=Human.energy;Fill(new Rect(12,barH*.72f,w*.23f,5),ui);Fill(new Rect(12,barH*.72f,w*.23f*energy,5),cyan);
      if(ended||paused||periodBreak){
        Rect pane=new Rect(w*.13f,h*.18f,w*.74f,h*.65f);Fill(pane,ui);
        Label(new Rect(pane.x,pane.y+8,pane.width,h*.075f),ended?"МАТЧ ЗАВЕРШЁН":periodBreak?periodSummary:"ПАУЗА",text+6,cyan,true);
        Label(new Rect(pane.x,pane.y+h*.09f,pane.width,h*.075f),user.code+"  "+userGoals+" : "+oppGoals+"  "+opp.code,text+5,white,true);
        string[] statNames={"БРОСКИ","СЕЙВЫ","СИЛОВЫЕ","ВНЕ ИГРЫ","ПРОБРОСЫ","ВБРАСЫВАНИЯ","ВЛАДЕНИЕ, %"};
        int[] aStats={userShots,saves[0],hits[0],offsides[0],icings[0],faceWins[0],Mathf.RoundToInt(100*possessionTime[0]/Mathf.Max(1, possessionTime[0]+possessionTime[1]))};
        int[] bStats={oppShots,saves[1],hits[1],offsides[1],icings[1],faceWins[1],Mathf.RoundToInt(100*possessionTime[1]/Mathf.Max(1, possessionTime[0]+possessionTime[1]))};
        for(int i=0;i<statNames.Length;i++){float yy=pane.y+h*(.18f+i*.042f);Label(new Rect(pane.x+8,yy,pane.width*.23f,h*.045f),aStats[i].ToString(),text,white);Label(new Rect(pane.x+pane.width*.24f,yy,pane.width*.52f,h*.045f),statNames[i],text-2,white);Label(new Rect(pane.x+pane.width*.77f,yy,pane.width*.23f-8,h*.045f),bStats[i].ToString(),text,white);}
        Rect r=new Rect(pane.x+pane.width*.12f,pane.y+h*.51f,pane.width*.76f,h*.075f);Fill(r,cyan);
        if(GUI.Button(r,ended?"ЗАСЧИТАТЬ РЕЗУЛЬТАТ":periodBreak?"СЛЕДУЮЩИЙ ПЕРИОД":"ПРОДОЛЖИТЬ",Txt(text,ui,TextAnchor.MiddleCenter,true))){
            if(ended){manager.CompletePlayableMatch(userGoals,oppGoals,ot);End();}
            else if(periodBreak){if(!ot)period++;elapsed=0;periodBreak=false;foreach(var p in players)p.energy=Mathf.Min(1,p.energy+.35f);ResetFaceoff();}
            else PauseMatch();
        }
        if(!ended&&!periodBreak){Rect quit=new Rect(pane.x+pane.width*.12f,pane.y+h*.595f,pane.width*.76f,h*.045f);if(GUI.Button(quit,"ВЫЙТИ БЕЗ РЕЗУЛЬТАТА",Txt(text-3,white,TextAnchor.MiddleCenter,true))){manager.ReturnFromMatch();End();}}
        return;
      }
      Fill(new Rect(w*.33f,h*.14f,w*.34f,h*.07f),ui);Label(new Rect(w*.26f,h*.135f,w*.48f,h*.07f),message,text,goalBanner>0||whistleTimer>0?cyan:white,true);
      if(ShortHanded(0)||ShortHanded(1)){
        int ps=ShortHanded(0)?0:1;float pt=players.Where(p=>p.side==ps).Max(p=>p.penalty);
        int c=Mathf.CeilToInt(pt*10f);string pk=(ShortHanded(0)&&ShortHanded(1)?"4 НА 4":ps==0?opp.code+"  БОЛЬШИНСТВО":user.code+"  БОЛЬШИНСТВО")+"  "+(c/60)+":"+(c%60).ToString("00");
        Rect power=new Rect(w*.27f,barH+8,w*.46f,Mathf.Max(22,h*.045f));Fill(power,new Color(.62f,.24f,.08f,.94f));Label(power,pk,text-2,white,true);
      }
      if(faceoff>0){
        Rect r=new Rect(w*.30f,h*.34f,w*.40f,h*.11f);Fill(r,ui);
        Label(r,faceoff>.44f?"ПРИГОТОВЬСЯ":"ЖМИ ПАС!",text+5,faceoff>.44f?white:cyan,true);
        Fill(new Rect(r.x,r.yMax,r.width,6),ui);Fill(new Rect(r.x,r.yMax,r.width*Mathf.Clamp01(1-faceoff/faceDrop),6),cyan);
      }
      if(w>h*1.1f)DrawMiniMap(new Rect(w*.015f,h*.18f,w*.13f,h*.28f));
      // Actual touch input is handled independently of OnGUI, permitting simultaneous skating and passing.
      float size=Mathf.Min(h*.29f,w*.33f);
      Vector2 center=new Vector2(w*.05f+size*.5f,h*.78f);
      if(aimFinger>=0)center=new Vector2(Mathf.Clamp(joy.x,size*.5f,w*.49f-size*.3f),Mathf.Clamp(h-joy.y,h*.43f,h-size*.5f));
      Rect joyRect=new Rect(center.x-size*.5f,center.y-size*.5f,size,size);Circle(joyRect,new Color(.08f,.17f,.25f,.60f));Circle(new Rect(center.x-size*.43f,center.y-size*.43f,size*.86f,size*.86f),new Color(.10f,.24f,.33f,.55f));
      float knob=size*.30f;Circle(new Rect(center.x-knob/2+move.x*size*.30f,center.y-knob/2-move.y*size*.30f,knob,knob),cyan);
      Label(new Rect(joyRect.x,joyRect.yMax-22,joyRect.width,21),"КАТАНИЕ",text-3,white);
      Button(Zone(.82f,.07f,.16f,.34f),owner==selected?"БРОСОК":"ОТБОР",new Color(.11f,.39f,.48f,.84f));
      Button(Zone(.60f,.06f,.19f,.18f),"ПАС",ui);Button(Zone(.60f,.27f,.19f,.17f),"ОТБОР",ui);Button(Zone(.82f,.48f,.16f,.13f),"СМЕНА",ui);
      if(shooting){Fill(new Rect(w*.82f,h*.57f,w*.16f,7),ui);Fill(new Rect(w*.82f,h*.57f,w*.16f*Mathf.Clamp01(shotHold/1.1f),7),cyan);}
    }
    void DrawMiniMap(Rect r){
        Fill(r,new Color(.025f,.05f,.08f,.83f));Fill(new Rect(r.x+3,r.y+3,r.width-6,r.height-6),new Color(.20f,.29f,.35f,.66f));
        for(int i=-1;i<=1;i++){float y=r.center.y+i*r.height*.125f;Fill(new Rect(r.x+3,y,r.width-6,1),i==0?mapColors[1]:mapColors[0]);}
        foreach(var p in players){if(p.penalty>0)continue;float x=r.center.x+p.pos.x/13f*(r.width*.46f),y=r.center.y-p.pos.z/30f*(r.height*.46f);float rad=p==Human?5:3;Fill(new Rect(x-rad,y-rad,rad*2,rad*2),mapColors[p.side]);}
        Vector3 v=puck.position;Fill(new Rect(r.center.x+v.x/13f*r.width*.46f-2,r.center.y-v.z/30f*r.height*.46f-2,4,4),white);
    }
    void End(){Active=false;if(puck!=null)SetPuckCarry(false);foreach(var p in players)if(p!=null&&p.root!=null)Destroy(p.root);Destroy(marker);Destroy(puckMarker);if(roundTex!=null)Destroy(roundTex);Destroy(this);}
}
