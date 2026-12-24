using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;

public class ClubManager : MonoBehaviour
{
    [Serializable] public class Player { public string name,pos; public int number,rating; }
    [Serializable] public class Team { public string id,name,city,code,color,accent,conference,homeColor,awayColor; public int attack,defense,goalie,rating; public Player[] players; }
    [Serializable] public class Catalog { public Team[] teams; }
    [Serializable] public class Record { public int gp,w,l,ot,pts,gf,ga; }
    [Serializable] public class Series { public int h,a,hw,aw; }
    [Serializable] public class Career { public int club,round,season=2026,training=0,staff=0,facility=0,tactic=0,practiceRound=-1,practiceBonus=0,playoffRound=0,champion=-1; public float cash=75,fans=50; public Record[] standings; public Series[] series; public string news="Контракт генерального менеджера подписан."; public string last="Сезон ещё не начался."; public int seed=49227; }
    public Team[] Teams {get;private set;}
    public Team Club => Teams[Mathf.Clamp(save==null?selected:save.club,0,Teams.Length-1)];
    public Team Opponent => Teams[NextOpponent()];
    public bool Practice {get; private set;}
    public bool MatchActive {get;private set;}
    int forcedHome=-1,forcedAway=-1;bool forcedOT;
    Career save; IceLab lab; int selected=9, conf=0, tab=0, page=0; bool picking=true;
    float switched; Font font; GUIStyle heading, smaller, body, button, stat, center;
    readonly Dictionary<string,Texture2D> images=new Dictionary<string,Texture2D>();
    readonly Color ink=new Color(.045f,.073f,.12f), panel=new Color(.079f,.126f,.19f), panel2=new Color(.105f,.165f,.24f), mint=new Color(.19f,.89f,.87f), muted=new Color(.62f,.71f,.79f);
    float W=1280,H=720; int practiceStart; int[] order;
    const string SaveKey="IceFaceoff.KHL.Career.V1";
    public void Init(IceLab host)
    {
        lab=host; var data=Resources.Load<TextAsset>("KHL/catalog");
        Teams=JsonUtility.FromJson<Catalog>(data.text).teams;
        font=Resources.Load<Font>("KHL/Russian");
        if(PlayerPrefs.HasKey(SaveKey)) { try {save=JsonUtility.FromJson<Career>(PlayerPrefs.GetString(SaveKey)); if(save==null||save.standings==null||save.standings.Length!=Teams.Length||save.club<0||save.club>=Teams.Length) save=null;}catch{save=null;} }
        if(save!=null){selected=save.club;picking=false;}
        switched=Time.unscaledTime;
    }
    public void ResetCareer(){ save=new Career{ club=selected,standings=Enumerable.Range(0,Teams.Length).Select(_=>new Record()).ToArray()}; picking=false; Switch(0); Store();}
    void Store(){if(save!=null){PlayerPrefs.SetString(SaveKey,JsonUtility.ToJson(save));PlayerPrefs.Save();}}
    void Switch(int n){tab=n;page=0;switched=Time.unscaledTime;}
    void DrawRect(Rect r,Color c) {Color old=GUI.color;GUI.color=c; GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;}
    GUIStyle Style(int size,Color c,TextAnchor a=TextAnchor.MiddleLeft,bool bold=false){var s=new GUIStyle(GUI.skin.label){font=font,fontSize=size,alignment=a,fontStyle=bold?FontStyle.Bold:FontStyle.Normal,wordWrap=false,richText=false, clipping=TextClipping.Clip};s.normal.textColor=c;return s;}
    void Label(Rect r,string t,int size=20,Color? c=null,bool bold=false,TextAnchor a=TextAnchor.MiddleLeft){GUI.Label(r,t,Style(size,c??Color.white,a,bold));}
    bool Btn(Rect r,string t,bool primary=false,bool enabled=true){ DrawRect(r,enabled?(primary?mint:panel2):new Color(.13f,.16f,.21f));var s=Style(20,enabled?(primary?ink:Color.white):muted,TextAnchor.MiddleCenter,true); bool old=GUI.enabled; GUI.enabled=enabled;bool pressed=GUI.Button(r,t,s);GUI.enabled=old;return pressed;}
    void Card(Rect r){DrawRect(r,panel);DrawRect(new Rect(r.x,r.y,r.width,2),new Color(.19f,.3f,.41f));}
    Texture2D Pic(string id){if(!images.ContainsKey(id))images[id]=Resources.Load<Texture2D>("KHL/"+id);return images[id];}
    void Img(Rect r,string id){var tex=Pic(id);if(tex!=null)GUI.DrawTexture(r,tex,ScaleMode.ScaleToFit,true);}
    Color ClubColor(Team t){return ColorUtility.TryParseHtmlString(t.homeColor,out Color c)?c:mint;}
    void Background(){DrawRect(new Rect(0,0,W,H),ink); for(int i=0;i<12;i++){float x=Mathf.Repeat(i*136+Time.unscaledTime*13, W+400)-200;DrawRect(new Rect(x,0,2,H),new Color(.10f,.18f,.26f,.28f));}
        DrawRect(new Rect(0,0,W,80),new Color(.02f,.04f,.075f));DrawRect(new Rect(0,79,W,2),mint);Label(new Rect(28,4,420,43),"ICE FACEOFF",30,Color.white,true);Label(new Rect(30,45,420,23),"КАРЬЕРА • СЕЗОН 2026/27",16,muted,true); Label(new Rect(970,4,280,65),"UNITY 6.3  /  KHL",20,mint,true,TextAnchor.MiddleRight);
    }
    void OnGUI(){
        if(Teams==null||Practice||MatchActive)return;
        float scale=Mathf.Min(Screen.width/W,Screen.height/H);var old=GUI.matrix;
        GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-W*scale)*.5f,(Screen.height-H*scale)*.5f,0),Quaternion.identity,new Vector3(scale,scale,1));
        Background();
        float offset=14*(1-Mathf.SmoothStep(0,1,Mathf.Clamp01((Time.unscaledTime-switched)*5)));
        GUI.BeginGroup(new Rect(0,81+offset,W,H-81-offset));
        if(picking) PickMenu(); else CareerMenu();
        GUI.EndGroup();GUI.matrix=old;
    }
    void PickMenu(){
        Label(new Rect(28,16,570,45),"ВЫБЕРИ СВОЙ КЛУБ",32,Color.white,true);
        if(Btn(new Rect(30,77,255,48),"ЗАПАД",conf==0)){conf=0;page=0;}
        if(Btn(new Rect(292,77,255,48),"ВОСТОК",conf==1)){conf=1;page=0;}
        int[] ids=Enumerable.Range(0,Teams.Length).Where(i=>Teams[i].conference==(conf==0?"Запад":"Восток")).OrderBy(i=>Teams[i].name).ToArray();
        for(int row=0;row<ids.Length;row++){int i=ids[row];Team t=Teams[i];Rect r=new Rect(30,137+row*38,517,35);DrawRect(r,i==selected?new Color(.15f,.36f,.44f):panel);
            Img(new Rect(r.x+8,r.y+3,29,29),t.id+"_logo");Label(new Rect(r.x+48,r.y,295,35),t.name,18);Label(new Rect(r.x+342,r.y,150,35),t.rating+"  ОБЩ",17,mint,true,TextAnchor.MiddleRight);
            if(GUI.Button(r,"",GUIStyle.none))selected=i;
        }
        Team c=Teams[selected];Card(new Rect(570,20,680,545));DrawRect(new Rect(570,20,680,7),ClubColor(c));
        Img(new Rect(605,48,136,136),c.id+"_logo");Label(new Rect(763,45,463,55),c.name,38,Color.white,true);Label(new Rect(765,102,470,36),c.city+"  •  "+c.conference,22,muted);
        Label(new Rect(766,140,450,50),"РЕЙТИНГ  "+c.rating,31,mint,true);
        Img(new Rect(610,202,295,240),c.id+"_home");Img(new Rect(925,202,295,240),c.id+"_away");Label(new Rect(610,441,295,30),"ДОМАШНЯЯ",18,muted,true,TextAnchor.MiddleCenter);Label(new Rect(925,441,295,30),"ГОСТЕВАЯ",18,muted,true,TextAnchor.MiddleCenter);
        Label(new Rect(610,481,600,35),"АТК "+c.attack+"  /  ЗАЩ "+c.defense+"  /  ВРТ "+c.goalie,23,Color.white,true,TextAnchor.MiddleCenter);
        if(Btn(new Rect(570,578,680,48),save==null?"НАЧАТЬ КАРЬЕРУ":"ПРОДОЛЖИТЬ КАРЬЕРУ",true)) {if(save==null)ResetCareer();else {selected=save.club;picking=false;Switch(0);}}
        if(save!=null&&Btn(new Rect(30,578,517,48),"ПРОДОЛЖИТЬ СОХРАНЕНИЕ")){selected=save.club;picking=false;Switch(0);}
    }
    void CareerMenu(){
        Team c=Club;Img(new Rect(27,11,60,60),c.id+"_logo");Label(new Rect(99,10,455,34),c.name,29,Color.white,true);Label(new Rect(99,44,440,26),"ГЕНЕРАЛЬНЫЙ МЕНЕДЖЕР   •   "+c.city,16,muted);
        Label(new Rect(680,10,570,34),$"{save.cash:0.0} млн ₽    •    ФАНАТЫ {save.fans:0}%",25,mint,true,TextAnchor.MiddleRight);
        Label(new Rect(680,44,570,26),$"СЕЗОН {save.season}/{(save.season+1)%100:00}  •  "+(save.round<68?"ТУР "+(save.round+1)+"/68":"ПЛЕЙ-ОФФ"),18,muted,true,TextAnchor.MiddleRight);
        string[] nav={"КЛУБ","СОСТАВ","ТАБЛИЦА","ФИНАНСЫ","ФОРМА"};
        for(int i=0;i<nav.Length;i++){if(Btn(new Rect(28+i*246,86,238,46),nav[i],tab==i))Switch(i);}
        switch(tab){case 0: Hub();break;case 1: Roster();break;case 2: Table();break;case 3: Finance();break;case 4: Kits();break;}
        Label(new Rect(28,606,1220,26),"НЕОФИЦИАЛЬНЫЙ ФАН-ПРОЕКТ   •   данные составов 22.12.2026   •   рейтинги и экономика игровые",15,muted);
    }
    void Hub(){
        Team c=Club; int op=NextOpponent();Team o=Teams[op];Record rec=save.standings[save.club];
        Card(new Rect(28,148,758,335));Label(new Rect(52,162,710,38),save.champion>=0?"СЕЗОН ЗАВЕРШЁН":save.round<68?"СЛЕДУЮЩИЙ МАТЧ":"ПЛЕЙ-ОФФ  •  РАУНД "+(save.playoffRound+1),25,mint,true);
        Img(new Rect(70,209,160,145),c.id+"_logo");Img(new Rect(578,209,160,145),o.id+"_logo");Label(new Rect(290,220,234,94), "VS",55,Color.white,true,TextAnchor.MiddleCenter);
        Label(new Rect(45,355,245,42),c.name,25,Color.white,true,TextAnchor.MiddleCenter);Label(new Rect(520,355,245,42),o.name,25,Color.white,true,TextAnchor.MiddleCenter);
        Label(new Rect(45,394,245,37),"РЕЙТИНГ "+c.rating,17,muted,true,TextAnchor.MiddleCenter);Label(new Rect(520,394,245,37),"РЕЙТИНГ "+o.rating,17,muted,true,TextAnchor.MiddleCenter);
        Label(new Rect(52,440,710,32),save.last,20,mint,true,TextAnchor.MiddleCenter);
        Card(new Rect(805,148,445,335));Label(new Rect(829,162,392,35),"СОСТОЯНИЕ КЛУБА",23,Color.white,true);
        Label(new Rect(829,213,380,40),$"{rec.pts} ОЧКОВ   /   {rec.gp} ИГР",31,mint,true);
        Label(new Rect(829,263,390,36),$"ПОБЕДЫ {rec.w}     ПОРАЖЕНИЯ {rec.l+rec.ot}",20,Color.white);
        Label(new Rect(829,304,390,36),$"ШАЙБЫ  {rec.gf} : {rec.ga}",22,muted);
        string[] tactics={"Баланс","Атака","Защита"};Label(new Rect(829,350,240,32),"ТАКТИКА",18,muted,true);
        if(Btn(new Rect(829,387,387,53),tactics[save.tactic]+"  ›")){save.tactic=(save.tactic+1)%3;Store();}
        Label(new Rect(827,446,390,28),save.practiceBonus>0?"Бонус тренировки: +"+save.practiceBonus:"Тренировка: бонус ещё не получен",17,mint);
        if(Btn(new Rect(28,502,475,64),save.champion>=0?"НАЧАТЬ НОВЫЙ СЕЗОН":"ИГРАТЬ МАТЧ 3D",true)){
            if(save.champion>=0){save.season++;save.round=0;save.playoffRound=0;save.champion=-1;save.series=null;save.standings=Enumerable.Range(0,Teams.Length).Select(_=>new Record()).ToArray();save.practiceRound=-1;save.practiceBonus=0;save.last="Новый сезон";Store();}
            else if(CanPlay())BeginPlayableMatch();else Advance();
        }
        if(Btn(new Rect(516,502,330,64),"ТРЕНИРОВКА 3D",false,save.champion<0)){BeginPractice();}
        if(Btn(new Rect(859,502,391,64),"СИМУЛИРОВАТЬ МАТЧ",false,save.champion<0)){Advance();}
        Label(new Rect(35,574,1210,29),save.news,19,muted);
    }
    void Roster(){
        Card(new Rect(28,148,1218,442));Label(new Rect(49,162,1180,34),"СОСТАВ • ИГРОВЫЕ РЕЙТИНГИ",24,Color.white,true);
        Label(new Rect(58,203,650,30),"№       ИГРОК",16,muted,true);Label(new Rect(735,203,190,30),"ПОЗИЦИЯ",16,muted,true);Label(new Rect(975,203,230,30),"РЕЙТИНГ",16,muted,true);
        for(int i=0;i<Club.players.Length;i++){Player p=Club.players[i];float y=239+i*37;DrawRect(new Rect(44,y,1178,34),i%2==0?panel2:panel);Label(new Rect(60,y,60,34),p.number.ToString(),20,mint,true);Label(new Rect(142,y,560,34),p.name,23);Label(new Rect(735,y,190,34),p.pos=="G"?"Вратарь":p.pos=="D"?"Защитник":"Нападающий",18,muted);Label(new Rect(975,y,220,34),Mathf.Min(99,p.rating+save.training).ToString(),24,Color.white,true);}
    }
    int[] Ranked(string conference) => Enumerable.Range(0,Teams.Length).Where(i=>Teams[i].conference==conference).OrderByDescending(i=>save.standings[i].pts).ThenByDescending(i=>save.standings[i].gf-save.standings[i].ga).ThenByDescending(i=>Teams[i].rating).ToArray();
    void Table(){
        Card(new Rect(28,148,1218,442));
        for(int side=0;side<2;side++){float x=45+side*600;string name=side==0?"Запад":"Восток";Label(new Rect(x,160,580,32),name.ToUpperInvariant(),24,mint,true);Label(new Rect(x,194,580,28)," #     КЛУБ                          И       В       О       Ш",16,muted,true);var list=Ranked(name);
            for(int j=0;j<list.Length;j++){int i=list[j];var t=Teams[i];var r=save.standings[i];float y=223+j*31;DrawRect(new Rect(x,y,577,29),i==save.club?new Color(.12f,.31f,.38f):j%2==0?panel2:panel);
              Label(new Rect(x+5,y,35,29),(j+1).ToString(),16,muted);Img(new Rect(x+34,y+2,27,25),t.id+"_logo");Label(new Rect(x+67,y,247,29),t.name,17);
              Label(new Rect(x+322,y,48,29),r.gp.ToString(),17);Label(new Rect(x+378,y,48,29),r.w.ToString(),17);Label(new Rect(x+434,y,48,29),r.pts.ToString(),17,mint,true);Label(new Rect(x+485,y,86,29),r.gf+":"+r.ga,16,muted);}
        }
    }
    void Finance(){
        Card(new Rect(28,148,1218,442));Label(new Rect(51,162,1170,44),"БЮДЖЕТ И РАЗВИТИЕ",29,Color.white,true);Label(new Rect(51,211,1170,50),$"ДОСТУПНО  {save.cash:0.0} млн ₽",33,mint,true);
        string[] titles={"ТРЕНИРОВОЧНЫЙ ЦЕНТР","ТРЕНЕРСКИЙ ШТАБ","АРЕНА И МАРКЕТИНГ"};string[] notes={"Повышает рейтинг игроков","Усиливает оборону и вратаря","Доход с домашних матчей"};int[] levels={save.training,save.staff,save.facility};
        for(int i=0;i<3;i++){float x=50+i*394;Card(new Rect(x,274,379,281));Label(new Rect(x+16,286,347,62),titles[i],19,Color.white,true);Label(new Rect(x+16,347,347,40),notes[i],18,muted);Label(new Rect(x+16,390,347,41),"УРОВЕНЬ "+levels[i]+"/5",25,mint,true);float price=10+levels[i]*5+i*3;bool can=levels[i]<5&&save.cash>=price;if(Btn(new Rect(x+16,476,347,56),levels[i]>=5?"МАКСИМУМ":$"УЛУЧШИТЬ  {price:0} млн",true,can)){save.cash-=price;if(i==0)save.training++;if(i==1)save.staff++;if(i==2)save.facility++;save.news="Инфраструктура улучшена.";Store();}}
    }
    void Kits(){Card(new Rect(28,148,1218,442));Label(new Rect(52,163,1170,40),"ФОРМА 2026/27  •  РЕКОНСТРУКЦИЯ ПО РЕФЕРЕНСАМ",24,Color.white,true);Img(new Rect(134,210,435,305),Club.id+"_home");Img(new Rect(712,210,435,305),Club.id+"_away");Label(new Rect(134,522,435,45),"ДОМАШНЯЯ",24,muted,true,TextAnchor.MiddleCenter);Label(new Rect(712,522,435,45),"ГОСТЕВАЯ",24,muted,true,TextAnchor.MiddleCenter);}
    int[,] Schedule(int round){
        int n=Teams.Length; int[] rot=Enumerable.Range(0,n).ToArray();int baseRound=round%(n-1);
        for(int i=0;i<baseRound;i++){int last=rot[n-1];for(int j=n-1;j>=2;j--)rot[j]=rot[j-1];rot[1]=last;}
        var games=new int[n/2,2];for(int k=0;k<n/2;k++){int a=rot[k],b=rot[n-1-k];if((round+k+round/(n-1))%2==1){int temp=a;a=b;b=temp;}games[k,0]=a;games[k,1]=b;}return games;
    }
    int NextOpponent(){if(save==null)return (selected+1)%Teams.Length;if(save.round<68){var g=Schedule(save.round);for(int i=0;i<g.GetLength(0);i++)if(g[i,0]==save.club)return g[i,1];else if(g[i,1]==save.club)return g[i,0];} else if(save.series!=null){foreach(var s in save.series)if(s.h==save.club)return s.a;else if(s.a==save.club)return s.h;}return (save.club+1)%Teams.Length;}
    int Poisson(System.Random r,double lambda){double l=Math.Exp(-lambda),v=1;int k=0;do{k++;v*=r.NextDouble();}while(v>l&&k<18);return k-1;}
    int[] Match(int h,int a,System.Random rand){
        Team x=Teams[h],y=Teams[a];float hb=h==save.club?save.training+save.practiceBonus:0,ab=a==save.club?save.training+save.practiceBonus:0;
        float hd=h==save.club?save.staff:0,ad=a==save.club?save.staff:0;
        float ha=h==save.club?(save.tactic==1?.34f:save.tactic==2?-.30f:0):0, aa=a==save.club?(save.tactic==1?.34f:save.tactic==2?-.30f:0):0;
        double l1=Mathf.Clamp(2.85f+(x.attack+hb-(y.defense+y.goalie)/2f-ad)*.10f+ha-aa*.5f,.9f,5.4f);
        double l2=Mathf.Clamp(2.55f+(y.attack+ab-(x.defense+x.goalie)/2f-hd)*.10f+aa-ha*.5f,.9f,5.4f);
        int g1=Poisson(rand,l1),g2=Poisson(rand,l2),ot=0;if(g1==g2){ot=1;if(rand.NextDouble()<l1/(l1+l2))g1++;else g2++;}return new[]{g1,g2,ot};
    }
    void RecordMatch(int h,int a,int[] g){
        var x=save.standings[h];var y=save.standings[a];x.gp++;y.gp++;x.gf+=g[0];x.ga+=g[1];y.gf+=g[1];y.ga+=g[0];
        if(g[0]>g[1]){x.w++;x.pts+=2;if(g[2]>0){y.ot++;y.pts++;}else y.l++;}else{y.w++;y.pts+=2;if(g[2]>0){x.ot++;x.pts++;}else x.l++;}
    }
    void ClubReport(int h,int a,int[] g){if(h!=save.club&&a!=save.club)return;bool win=(h==save.club)==(g[0]>g[1]);save.last=Teams[h].code+"  "+g[0]+" : "+g[1]+"  "+Teams[a].code+(g[2]>0?"  ОТ":"");
        save.fans=Mathf.Clamp(save.fans+(win?1.1f:-.7f),10,100);float gain=(h==save.club?2.1f+save.facility*.45f+save.fans*.015f:1.2f)+(win?.8f:0)-1.4f;save.cash=Mathf.Max(0,save.cash+gain);save.news=(win?"Победа! ":"Поражение. ")+$"Баланс матча {gain:+0.0;-0.0;0} млн ₽";}
    void StartPlayoffs(){var w=Ranked("Запад");var e=Ranked("Восток");var list=new List<Series>();foreach(var c in new[]{w,e})for(int k=0;k<4;k++)list.Add(new Series{h=c[k],a=c[7-k]});save.series=list.ToArray();save.playoffRound=0;save.news="Регулярный чемпионат завершён. 16 клубов в плей-офф.";}
    void Advance(){
        var rng=new System.Random(save.seed++);if(save.round<68){var games=Schedule(save.round);for(int j=0;j<games.GetLength(0);j++){int h=games[j,0],a=games[j,1];int[] g=Result(h,a,rng);RecordMatch(h,a,g);ClubReport(h,a,g);}save.round++;if(save.round==68)StartPlayoffs();}
        else if(save.series!=null&&save.champion<0){foreach(var s in save.series){if(s.hw>=4||s.aw>=4)continue;bool reverse=(s.hw+s.aw)%2==1;int h=reverse?s.a:s.h,a=reverse?s.h:s.a;var g=Result(h,a,rng);if((g[0]>g[1])==(!reverse))s.hw++;else s.aw++;ClubReport(h,a,g);}
            if(save.series.All(s=>s.hw>=4||s.aw>=4)){int[] winners=save.series.Select(s=>s.hw>=4?s.h:s.a).ToArray();if(winners.Length==1){save.champion=winners[0];save.news="Чемпион сезона: "+Teams[save.champion].name;save.last=save.news;if(save.champion==save.club)save.cash+=25;}else{var next=new List<Series>();for(int i=0;i<winners.Length;i+=2)next.Add(new Series{h=winners[i],a=winners[i+1]});save.series=next.ToArray();save.playoffRound++;}}}
        save.practiceBonus=0;Store();
    }
    void BeginPractice(){Practice=true;practiceStart=lab.Goals;lab.ConfigureClub(Club,Opponent);}
    public void EndPractice(){if(!Practice)return;int fresh=lab.Goals-practiceStart;if(save.practiceRound!=save.round&&fresh>0){save.practiceBonus=Mathf.Min(3,fresh);save.practiceRound=save.round;save.news="Тренировка завершена: +"+save.practiceBonus+" к атаке на следующий матч.";Store();}Practice=false;Switch(0);}

    bool CanPlay(){if(save.round<68)return true;return save.series!=null&&save.series.Any(s=>(s.h==save.club||s.a==save.club)&&s.hw<4&&s.aw<4);}
    int[] Result(int h,int a,System.Random rng){
        if(forcedHome>=0&&(h==save.club||a==save.club)){
            return h==save.club?new[]{forcedHome,forcedAway,forcedOT?1:0}:new[]{forcedAway,forcedHome,forcedOT?1:0};
        }
        return Match(h,a,rng);
    }
    void BeginPlayableMatch(){MatchActive=true; var m=lab.gameObject.AddComponent<MatchGame>();m.StartMatch(lab,this,Club,Opponent);}
    public void CompletePlayableMatch(int goals,int conceded,bool overtime){forcedHome=goals;forcedAway=conceded;forcedOT=overtime;Advance();forcedHome=-1;forcedAway=-1;MatchActive=false;Switch(0);}
    public void ReturnFromMatch(){MatchActive=false;Switch(0);}
}
