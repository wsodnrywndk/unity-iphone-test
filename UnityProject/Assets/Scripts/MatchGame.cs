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
        public Transform left,right,shinL,shinR,armL,armR,torso; public Quaternion ql,qr,qsl,qsr,qal,qar,qt; public float phase,cool;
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
                p.left=Joint(all,"Thigh_L");p.right=Joint(all,"Thigh_R");p.shinL=Joint(all,"Shin_L");p.shinR=Joint(all,"Shin_R");p.armL=Joint(all,"Arm_L");p.armR=Joint(all,"Arm_R");p.torso=Joint(all,"Torso");
                p.ql=Rest(p.left);p.qr=Rest(p.right);p.qsl=Rest(p.shinL);p.qsr=Rest(p.shinR);p.qal=Rest(p.armL);p.qar=Rest(p.armR);p.qt=Rest(p.torso);
                players[side*6+role]=p;
            }
        }
        // Position all skaters first; optional visual markers must never block match startup.
        ResetFaceoff(); cam.fieldOfView=49; camAt=Vector3.zero;
        marker=TryMarker("Selected player marker",1.2f,new Color(.12f,.85f,.91f));
        puckMarker=TryMarker("Puck visibility marker",.46f,new Color(.13f,.27f,.39f));
        Active=true; Debug.Log("MATCH READY: 12 skaters positioned");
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
    static Quaternion Rest(Transform t)=>t==null?Quaternion.identity:t.localRotation;
    void ResetFaceoff()
    {
        Vector3[] basePos={new Vector3(0,0,-1.3f),new Vector3(-5.5f,0,-3.3f),new Vector3(5.5f,0,-3.3f),new Vector3(-5.1f,0,-10.5f),new Vector3(5.1f,0,-10.5f),new Vector3(0,0,-25.5f)};
        owner=-1; passTarget=-1; lastTouch=-1; releaseLock=.6f; faceoff=1.45f; selected=0; move=Vector2.zero;shooting=false;aimFinger=-1;shotFinger=-1; ++aiTimer;
        puck.isKinematic=false; puck.position=new Vector3(0,.08f,0);puck.linearVelocity=Vector3.zero;puck.angularVelocity=Vector3.zero;prevZ=0;
        for(int i=0;i<players.Length;i++){var p=players[i];p.pos=basePos[p.role]*Dir(p.side);p.vel=Vector3.zero;p.face=Vector3.forward*Dir(p.side);p.root.transform.SetPositionAndRotation(p.pos,Quaternion.LookRotation(p.face));p.cool=0;}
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
        if(faceoff>0){faceoff-=dt;if(faceoff<=0){message="ИГРА";releaseLock=0;}return;}
        if(goalBanner>0){goalBanner-=dt;if(goalBanner<=0){if(ot){Finish();return;}ResetFaceoff();}return;}
        elapsed+=dt;
        if(elapsed>=PeriodSeconds){if(period<3){period++;elapsed=0;ResetFaceoff();return;} if(userGoals!=oppGoals){Finish();return;}ot=true;elapsed=0;ResetFaceoff();return;}
        releaseLock=Mathf.Max(0,releaseLock-dt);aiTimer-=dt;
        Vector3 pp=puck.position;Vector3 focus=owner>=0?players[owner].pos:Flat(pp);
        int chaseHome=Nearest(focus,0),chaseAway=Nearest(focus,1);
        for(int i=0;i<players.Length;i++){
            Skater p=players[i];p.cool=Mathf.Max(0,p.cool-dt);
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
        for(int i=0;i<players.Length;i++){Skater p=players[i];p.root.transform.SetPositionAndRotation(p.pos,Quaternion.LookRotation(p.face));Animate(p,dt);}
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
                    if(UnityEngine.Random.value<quality*(1-danger*.42f)){puck.linearVelocity=new Vector3(Mathf.Sign(diff.x==0?.1f:diff.x)*5.8f,.25f,Dir(side)*12.8f);releaseLock=.38f;lastTouch=i;message="СЕЙВ";}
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
    void Animate(Skater p,float dt){
        float amount=Mathf.Clamp01(p.vel.magnitude/7.8f);p.phase+=dt*(3.4f+amount*6.4f);
        float wave=Mathf.Sin(p.phase), stride=wave*amount;float glide=Mathf.Abs(stride);
        if(p.role==5){if(p.torso!=null)p.torso.localRotation=p.qt*Quaternion.Euler(7+amount*8,0,0);if(p.left!=null)p.left.localRotation=p.ql*Quaternion.Euler(0,0,-6-amount*9);if(p.right!=null)p.right.localRotation=p.qr*Quaternion.Euler(0,0,6+amount*9);return;}
        if(p.left!=null)p.left.localRotation=p.ql*Quaternion.Euler(-9*amount+stride*20,0,-glide*14);
        if(p.right!=null)p.right.localRotation=p.qr*Quaternion.Euler(-9*amount-stride*20,0,glide*14);
        if(p.shinL!=null)p.shinL.localRotation=p.qsl*Quaternion.Euler(Mathf.Max(0,-stride)*21,0,0);
        if(p.shinR!=null)p.shinR.localRotation=p.qsr*Quaternion.Euler(Mathf.Max(0,stride)*21,0,0);
        if(p.torso!=null)p.torso.localRotation=p.qt*Quaternion.Euler(7*amount,0,-stride*5);
        if(p.armL!=null)p.armL.localRotation=p.qal*Quaternion.Euler(stride*9,0,0);
        if(p.armR!=null)p.armR.localRotation=p.qar*Quaternion.Euler(-stride*9,0,0);
    }
    int Nearest(Vector3 point,int side){int start=side*6,b=start;float d=float.PositiveInfinity;for(int i=start;i<start+5;i++){float q=Dist(players[i].pos,point);if(q<d){d=q;b=i;}}return b;} // replaced below to avoid changing loop bound
    void SwitchPlayer(){if(owner>=0&&players[owner].side==0){selected=owner;return;}int best=-1;float dist=float.MaxValue;for(int i=0;i<5;i++){if(i==selected)continue;float d=Dist(players[i].pos,puck.position);if(d<dist){dist=d;best=i;}}if(best>=0)selected=best;}
    void Release(int i,Vector3 target,float speed,float lift){Skater p=players[i];Vector3 dir=Flat(target-p.pos).normalized;if(dir.sqrMagnitude<.1f)dir=p.face;owner=-1;lastTouch=i;p.cool=.65f;releaseLock=.19f;puck.position=p.pos+dir*.93f+Vector3.up*.065f;puck.linearVelocity=dir*speed+Vector3.up*lift;puck.angularVelocity=new Vector3(0,18,0);}
    void Shoot(int i,float power,bool human){
        if(owner!=i)return;Skater p=players[i];int dir=Dir(p.side);float x=human?Mathf.Clamp(move.x*.72f,-.78f,.78f):UnityEngine.Random.Range(-.72f,.72f);
        if(human&&Mathf.Abs(move.x)<.12f)x=-Mathf.Sign(players[(1-p.side)*6+5].pos.x+.01f)*.52f;
        passTarget=-1;Release(i,new Vector3(x,0,dir*(Goal+.12f)),power,Mathf.Lerp(.02f,1.1f,(power-22f)/17f)); if(p.side==0)userShots++;else oppShots++;message="БРОСОК";
    }
    void Pass(int i,bool human){
        if(owner!=i)return;Skater p=players[i];int best=-1;float score=-9999;int start=p.side*6;
        Vector3 aim=human&&move.sqrMagnitude>.12f?new Vector3(move.x,0,move.y).normalized:Vector3.forward*Dir(p.side);
        for(int j=start;j<start+5;j++){if(j==i)continue;Vector3 dif=Flat(players[j].pos-p.pos);float d=dif.magnitude;if(d<1.8f)continue;float prog=Vector3.Dot(dif.normalized,aim)*6f-d*.14f;foreach(var guard in players)if(guard.side!=p.side&&guard.role!=5){float lane=Dist(guard.pos,p.pos+dif*Mathf.Clamp01(Vector3.Dot(Flat(guard.pos-p.pos),dif)/Mathf.Max(.1f,dif.sqrMagnitude)));if(lane<1.1f)prog-=1.4f;}if(prog>score){score=prog;best=j;}}
        if(best<0)return;passTarget=best;Vector3 target=players[best].pos+players[best].vel*.32f;float speed=Mathf.Clamp(Dist(p.pos,target)*1.55f,11f,23f);Release(i,target,speed,0);message="ПЕРЕДАЧА";
    }
    void Poke(int i,bool human){Skater p=players[i];if(p.cool>0)return;p.cool=human?.42f:.85f;
        if(owner>=0&&players[owner].side!=p.side&&Dist(players[owner].pos,p.pos)<(human?1.85f:1.30f)){
           int old=owner;Vector3 d=Flat(puck.position-players[old].pos);owner=-1;players[old].cool=.75f;passTarget=-1;lastTouch=i;releaseLock=.14f;puck.linearVelocity=d.normalized*6f+p.vel*.35f; message="ОТБОР";
        }else if(owner<0&&Dist(p.pos,puck.position)<1.32f){owner=i;lastTouch=i;if(p.side==0)selected=i;message="ПОДБОР";}
    }
    void GoalScored(bool home){message=home?"ГОООЛ!":"ГОЛ СОПЕРНИКА";goalBanner=2.4f;owner=-1;puck.linearVelocity*=.18f;puck.angularVelocity*=.2f;}
    void Finish(){ended=true;message="МАТЧ ЗАВЕРШЁН";puck.linearVelocity=Vector3.zero;foreach(var p in players)p.vel=Vector3.zero;}
    void LateUpdate(){if(!Active)return;Vector3 target=(Flat(puck.position)*.62f+Human.pos*.38f);target.x=Mathf.Clamp(target.x,-4f,4f);target.z=Mathf.Clamp(target.z,-14f,14f);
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
