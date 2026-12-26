using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        static readonly Color Frost=new(.46f,.89f,1);
        static readonly int[] PresetGem={3,2,0,2,0,1,2,3,0,1};
        static readonly Color Midnight=new(.008f,.03f,.079f,.94f);
        static readonly Color[] PresetInk={new(1,.84f,.52f),Frost,new(1,.43f,.48f),new(.65f,.56f,1),
            new(1,.64f,.44f),new(.48f,1,.76f),Frost,new(.76f,.62f,1),new(1,.41f,.51f),new(1,.84f,.52f)};
        void LabText(Rect r,string text,float size,Color color,bool bold=false) =>
            Word(r,text,size,color,bold,TextAnchor.MiddleLeft);

        void LabButton(Rect r,string text,bool on=false,Color? hue=null)
        {
            bool hot=r.Contains(_pointer);
            var c=hue??Frost;
            Box(r,Fade(c,on?.18f:hot?.15f:.064f));
            Box(new Rect(r.x,r.yMax-1,r.width,1),Fade(c,on?1:hot?.74f:.23f));
            Word(r,text,11.2f,on || hot?c:Pearl,on);
        }
        void DrawLab()
        {
            Box(new Rect(20,11,812,456),new Color(.008f,.026f,.065f,.946f));
            Box(new Rect(20,11,812,1),Fade(Gold,.79f));
            Box(new Rect(20,466,812,1),Fade(Mist,.35f));
            Box(new Rect(20,51,812,1),Fade(Mist,.21f));
            Box(new Rect(20,411,812,1),Fade(Mist,.21f));
            Box(new Rect(164,52,1,359),Fade(Mist,.21f));
            Spark(82,11,21,Gold);
            LabText(new Rect(38,13,143,36),"宇宙实验室",19.4f,Gold,true);
            LabText(new Rect(178,14,420,34),"当前方案    /    "+_labName,12,Pearl,true);
            Word(new Rect(485,14,236,34),"实验规则仅在这里启动的对局生效",10,Mist,false,TextAnchor.MiddleRight);
            LabButton(LabBack,"返回   Esc");
            for (int i=0;i<LabGroups.Length;i++)
            {
                var r=Category(i);
                bool chosen=i==_labGroup;
                Color c=chosen?Gold:r.Contains(_pointer)?Frost:Pearl;
                if (chosen || r.Contains(_pointer))
                {
                    Box(r,Fade(c,chosen?.13f:.09f));
                    Box(new Rect(r.x,r.y,1.6f,r.height),c);
                }
                if (chosen) Arrow(r.xMax-9,r.center.y,1,c);
                Word(new Rect(r.x+4,r.y,25,r.height),i==0?"★":i==Archive?"◇":i.ToString("00"),9.4f,chosen?c:Mist);
                LabText(new Rect(r.x+34,r.y,r.width-36,r.height),LabGroups[i],11.6f,c,chosen);
            }
            LabText(new Rect(179,56,142,31),LabGroups[_labGroup],15.2f,Pearl,true);
            string help;
            if (_labGroup==0)
            {
                Word(new Rect(347,57,460,30),"点击套用整套规则，随后可分项修改",10.6f,Mist,false,TextAnchor.MiddleRight);
                for (int i=0;i<LabPresets.Names.Length;i++) DrawPreset(i);
                help="鼠标滚轮切换分类    ·    右下角选择自动观战或亲自指挥    ·    空格开始";
            }
            else if (_labGroup==Archive)
            {
                DrawLabArchive();
                help="配置码包含全部四方和全局规则。复制后即可分享，导入不会覆盖已保存的预设。";
            }
            else
            {
                if (_labGroup==9)
                    Word(new Rect(430,57,377,30),"全局设置     /     从左到右排列六格技能",10.5f,Mist,false,TextAnchor.MiddleRight);
                else for (int i=0;i<5;i++)
                    LabButton(Scope(i),i==0?"全部阵营":Sides[i-1],_labTeam==i-1,i==0?Frost:SideColors[i-1]);
                int focus=_labRow;
                for (int i=0;i<LabRows.Length;i++)
                {
                    DrawLabLine(LabRows[i],i);
                    if (_labEdit==null && LabLine(i).Contains(_pointer)) focus=i;
                }
                var o=LabRows[focus];
                help=o.spec.hint;
                if (_labEdit!=null)
                {
                    string bounds=(_labEdit.spec.min*_labEdit.Scale).ToString("G5")+" ~ "+(_labEdit.spec.max*_labEdit.Scale).ToString("G5")+_labEdit.spec.unit;
                    help="范围  "+bounds+"    ·    支持 1K / 1M / 1B / 1T / 1e20    ·    回车确认，Esc 取消";
                    if (_labInput.Length>18)
                    {
                        string preview=_labInput.Length>LabOption.MaxInputLength ? "输入过长，建议使用科学计数法" :
                            _labEdit.TryParse(_labInput,out double v) ? "预览  "+_labEdit.Display(v) : "数值无效或超出范围";
                        help=preview+"    ·    范围  "+bounds+"    ·    Ctrl+A 重输，Esc 取消";
                    }
                }
                else if (help.Length==0) help=_labGroup==10?
                    "等权时按落点释放，禁用项重抽。非零权重不同则随机抽取，全部为 0 时不释放。":
                    "拖动滑条，或点击数值直接输入    ·    方向键选择和微调    ·    滚轮切换分类";
            }

            bool notice=!string.IsNullOrEmpty(_labToast) && Time.unscaledTime<_labUntil;
            Box(new Rect(178,383,630,22),Fade(notice?Gold:Frost,.06f));
            LabText(new Rect(186,383,615,22),notice?_labToast:help,10.2f,notice?Gold:Mist);
            LabButton(LabReset,"恢复默认");
            LabButton(LabRandom,"随机参数",false,Gold);
            LabButton(LabLibrary,"保存 / 导入",_labGroup==Archive);
            Word(new Rect(354,422,142,30),"本局身份",10.7f,Mist,false,TextAnchor.MiddleRight);
            LabButton(LabPilot,_labPilot<0?"自动观战":Sides[_labPilot]+"指挥官",true,_labPilot<0?Frost:SideColors[_labPilot]);
            Arrow(520,437,-1,Pearl);
            Arrow(631,437,1,Pearl);
            RailButton(LabLaunch,"开始实验",true);
        }

        void DrawPreset(int i)
        {
            var r=LabPreset(i);
            bool chosen=_labName==LabPresets.Names[i],hot=r.Contains(_pointer) || i==_labPresetFocus;
            var c=PresetInk[i];
            Box(r,Fade(c,chosen?.18f:hot?.13f:.061f));
            Box(new Rect(r.x,r.y,1.4f,r.height),Fade(c,chosen||hot?1:.67f));
            float x=r.x+27,y=r.center.y;
            Spark(x,y,22,Fade(c,.45f));
            float t=Time.unscaledTime*.84f+i;
            Box(new Rect(x-10,y-10,20,20),Color.white,_gems[PresetGem[i]]);
            for (int j=0;j<12;j++)
            {
                float a=t+Mathf.PI*j/6;
                float dx=15*Mathf.Cos(a),dy=7*Mathf.Sin(a);
                Spark(x+dx,y+dy-dx*.51f,j==0?4.3f:1.3f,c);
            }
            LabText(new Rect(r.x+52,r.y+3,212,23),LabPresets.Names[i],13.5f,chosen?Gold:Pearl,true);
            LabText(new Rect(r.x+52,r.y+25,250,21),LabPresets.Details[i],10.25f,Mist);
            if (chosen) Word(new Rect(r.xMax-55,r.y+4,50,20),"已套用",9.5f,Gold);
            else Arrow(r.xMax-14,y,1,hot?c:Mist);
        }

        void DrawLabLine(LabOption o,int i)
        {
            Rect r=LabLine(i),track=LabTrack(i),value=LabValue(i);
            bool editing=_labEdit==o;
            bool hot=r.Contains(_pointer) || _labRow==i;
            bool mixed=o.Mixed(_labDraft,_labTeam);
            double n=o.Read(_labDraft,_labTeam);
            var accent=editing?Gold:o.global?Frost:_labTeam<0?Frost:SideColors[_labTeam];
            Box(r,Fade(accent,editing?.13f:hot?.089f:.033f));
            if (hot) Box(new Rect(r.x,r.y,1.5f,r.height),accent);
            LabText(new Rect(r.x+11,r.y,141,r.height),o.spec.label,11.6f,hot?accent:Pearl,hot);
            if (o.global && _labGroup!=9) Word(new Rect(296,r.y,37,r.height),"全局",9.3f,Frost);
            if (!o.Discrete)
            {
                float fill=o.Position(n);
                Box(new Rect(track.x,track.center.y-1.4f,track.width,2.8f),Fade(Mist,.21f));
                if (!mixed)
                {
                    float w=track.width*fill;
                    Box(new Rect(track.x,track.center.y-1.4f,w,2.8f),Fade(accent,.73f));
                    Box(new Rect(track.x+w-2,track.center.y-5,4,10),accent);
                }
            }
            else if (o.toggle)
            {
                if (!mixed) for (int j=0;j<2;j++)
                {
                    bool on=j==1;
                    Rect state=new Rect(track.x+track.width-105+53*j,track.y,51,track.height);
                    Box(state,Fade(accent,(n>0)==on?.15f:.04f));
                    Word(state,on?"开":"关",10.4f,(n>0)==on?accent:Mist);
                }
            }
            else if (o.spec.choices.Length<=5)
            {
                float w=track.width/o.spec.choices.Length;
                for (int j=0;j<o.spec.choices.Length;j++)
                {
                    bool active=!mixed && n==o.spec.min+j;
                    var s=new Rect(track.x+w*j,track.y,w-2,track.height);
                    if(active) Box(s,Fade(accent,.14f));
                    Word(s,o.spec.choices[j],9.4f,active?accent:Mist,active);
                }
            }
            Arrow(622,r.center.y,-1,accent);
            Arrow(791,r.center.y,1,accent);
            Box(value,editing && _labReplace?Fade(Gold,.28f):Midnight);
            string str=editing?_labInput+(Time.unscaledTime%1<.5f?"|":""):mixed?"各方不同":o.Display(n);
            if (str.Length>19) str=str.Substring(0,5)+"…"+str.Substring(str.Length-13);
            Word(value,str,str.Length>13?9.4f:11.5f,editing?Gold:mixed?Mist:accent,true);
        }

        void DrawLabArchive()
        {
            Word(new Rect(345,57,460,30),"本机保存    /    五个独立存档位",10.6f,Mist,false,TextAnchor.MiddleRight);
            for(int i=0;i<5;i++)
            {
                float y=102+i*46;
                var key=_labKey+i;
                Box(new Rect(178,y-6,631,40),Fade(Frost,.046f));
                LabText(new Rect(191,y,85,28),"预设  0"+(i+1),12.3f,Gold,true);
                LabText(new Rect(287,y,285,28),PlayerPrefs.GetString(key+".label","空存档"),11,Mist);
                LabButton(LabStore(i,false),"读取");
                bool confirming=_labSave==i && Time.unscaledTime<_labUntil;
                LabButton(LabStore(i,true),confirming?"确认覆盖":"保存到此处",confirming,Gold);
            }
            LabButton(LabExchange(false),"复制配置码");
            LabButton(LabExchange(true),"从剪贴板导入");
        }
    }
}
