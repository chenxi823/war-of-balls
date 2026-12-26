using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        static readonly string[] LabGroups = { "趣味预设","弹珠成长","增值与融合","弹珠物理","炮台防御","机枪射击",
            "技能威力","风暴与狙击","大球规则","技能带","技能触发","领土收益","光点升级","联盟与胜负","我的预设" };
        static readonly LabOption[][] LabLists=BuildLabLists();
        static LabOption[][] BuildLabLists()
        {
            var groups=new LabOption[LabGroups.Length][];
            for (int i=0;i<groups.Length;i++) groups[i]=LabOption.All.FindAll(o=>o.spec.group==i).ToArray();
            return groups;
        }
        const int Archive=14;
        string _labKey=Pref+"Lab1.";
        LabRules _labDraft, _labSession;
        LabOption _labEdit, _labDrag;
        int _labGroup, _labTeam=-1, _labPilot=-1, _labRow, _labSave=-1, _labPresetFocus=-1;
        string _labInput, _labToast, _labName="标准规则", _chaosMessage;
        float _labUntil, _chaosUntil;
        double _chaosNext;
        bool _labReplace, _labEdited;
        System.Random _chaosRandom;
        readonly System.Random _labRandom=new();
        bool LabPlaying => _battle?.lab!=null && !ShowingResults;
        LabOption[] LabRows => LabLists[_labGroup];

        static Rect Category(int i) => new(32,57+i*23.65f,123,22);
        static Rect Scope(int t) => new(460+70*t,61,66,23);
        static Rect LabLine(int i) => new(177,92+i*31.8f,631,29);
        static Rect LabTrack(int i) => new(349,96+i*31.8f,244,21);
        static Rect LabValue(int i) => new(644,95+i*31.8f,124,23);
        static Rect LabPreset(int i) => new(178+i%2*319,92+i/2*56.5f,311,51);
        static Rect LabStore(int i,bool save) => new(save?699:587,102+i*46,99,28);
        static Rect LabExchange(bool import) => new(import?498:178,341,311,31);
        static Rect LabBack => new(738,20,70,26);
        static Rect LabReset => new(32,422,98,30);
        static Rect LabRandom => new(138,422,100,30);
        static Rect LabLibrary => new(247,422,100,30);
        static Rect LabPilot => new(509,422,133,30);
        static Rect LabLaunch => new(652,420,157,34);

        void OpenLab()
        {
            _labDraft ??= new LabRules();
            _labEdit=_labDrag=null;
            _labSave=-1;
            _labToast=null;
            OpenPage(Page.Lab);
        }

        void LabGroup(int group)
        {
            _labGroup=group;
            _labPresetFocus=-1;
            _labRow=0;
            _labSave=-1;
            _labToast=null;
            _labEdit=_labDrag=null;
        }
        void Toast(string text)
        {
            _labToast=text;
            _labUntil=Time.unscaledTime+3.5f;
        }
        void ChangeDraft(LabRules r,string name)
        {
            _labDraft=r;
            _labName=name;
            _labTeam=-1;
            _labSave=-1;
            if (_labPilot>=0 && r.teams[_labPilot].alliance<0) _labPilot=-1;
            Toast("已应用  ·  "+name+"       选择左侧分类可继续修改");
        }
        void SetLabValue(LabOption o,double value)
        {
            o.Set(_labDraft,_labTeam,value);
            if (_labPilot>=0 && _labDraft.teams[_labPilot].alliance<0) _labPilot=-1;
            _labName="自定义规则";
            _labToast=null;
        }
        void LabStep(LabOption o,int delta)
        {
            double v=o.Read(_labDraft,_labTeam);
            if (o.Discrete)
            {
                v+=delta;
                if(v<o.spec.min) v=o.spec.max;
                else if(v>o.spec.max) v=o.spec.min;
            }
            else
            {
                double step=o.integer?1:o.Percent?.01:o.spec.max==LabRules.Maximum?Math.Max(1,Math.Pow(10,Math.Floor(Math.Log10(Math.Max(1,v)))-1)):.1;
                if (o.Key=="gunCost") step=.0001;
                v+=delta*step;
            }
            SetLabValue(o,v);
        }
        void BeginLabInput(LabOption o)
        {
            _labEdit=o;
            _labReplace=true;
            _labEdited=false;
            _labToast=null;
            _labInput=o.Editable(o.Read(_labDraft,_labTeam));
        }
        bool CommitLabInput()
        {
            if(_labEdited)
            {
                if (!_labEdit.TryParse(_labInput,out double v))
                {
                    Toast(_labInput.Length>LabOption.MaxInputLength
                        ? "输入过长，可用 1e100 等科学计数法。按 Ctrl+A 重输或 Esc 取消"
                        : "请输入范围内的数值，或按 Esc 取消输入");
                    return false;
                }
                SetLabValue(_labEdit,v);
            }
            _labEdit=null;
            return true;
        }
        void LabType()
        {
            bool ctrl=Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.A)) { _labReplace=true; return; }
            if (ctrl && Input.GetKeyDown(KeyCode.C)) { GUIUtility.systemCopyBuffer=_labInput; return; }
            if (ctrl && Input.GetKeyDown(KeyCode.V))
            {
                PasteLabText(GUIUtility.systemCopyBuffer?.Trim());
                return;
            }
            if (Input.GetKeyDown(KeyCode.Delete)) { _labInput=""; _labReplace=false; _labEdited=true; _labToast=null; }
            AppendLabText(Input.inputString);
        }
        void PasteLabText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            _labEdited=true;
            if (text.Length>LabOption.MaxInputLength)
            {
                _labInput="";
                _labReplace=true;
                Toast("粘贴内容过长，请使用 1e100 等科学计数法");
                return;
            }
            _labInput=text;
            _labReplace=false;
            _labToast=null;
        }
        void AppendLabText(string text)
        {
            foreach(char c in text)
            {
                if (c!='\b' && "0123456789.eE+-kKmMbBtT/%".IndexOf(c)<0) continue;
                if (_labReplace) _labInput="";
                _labReplace=false;
                _labEdited=true;
                _labToast=null;
                if (c=='\b') { if(_labInput.Length>0) _labInput=_labInput.Substring(0,_labInput.Length-1); }
                // Keep one character past the limit to reject a long typed
                // number instead of silently saving its prefix.
                else if (_labInput.Length<=LabOption.MaxInputLength) _labInput+=c;
            }
        }
        void LabStart()
        {
            int alliance=-1;
            bool enemies=false;
            foreach (var t in _labDraft.teams)
            {
                if (t.alliance<0) continue;
                if (alliance>=0 && alliance!=t.alliance) enemies=true;
                alliance=t.alliance;
            }
            if (!enemies)
            {
                LabGroup(13);
                Toast("需要两个敌对联盟。请选择单个阵营修改「所属联盟」。");
                return;
            }
            BeginRound(_labPilot,LabOption.Copy(_labDraft));
        }
        void StepChaos()
        {
            var rules=_battle.lab;
            if (rules==null || rules.chaos<=0 || _battle.time/BasePace<_chaosNext) return;
            _chaosNext+=rules.chaos;
            _chaosMessage=LabPresets.Change(rules,_chaosRandom);
            _chaosUntil=_battle.time+4*BasePace;
        }
        void DrawLabNotice()
        {
            if (_chaosMessage==null || _battle.time>_chaosUntil) return;
            var r=new Rect(156,5,191,20);
            Box(r,Color.white,_rail);
            Word(r,_chaosMessage,10,Gold,true);
        }

        void AccessSlot(int index,bool save)
        {
            string key=_labKey+index;
            if (!save)
            {
                _labSave=-1;
                if (LabOption.Decode(PlayerPrefs.GetString(key),out var r)) ChangeDraft(r,"存档 "+(index+1));
                else Toast("此位置暂无有效预设");
                return;
            }
            if (PlayerPrefs.HasKey(key) && (_labSave!=index || Time.unscaledTime>=_labUntil))
            {
                _labSave=index;
                Toast("再次点击确认覆盖存档 "+(index+1));
                return;
            }
            PlayerPrefs.SetString(key,LabOption.Encode(_labDraft));
            PlayerPrefs.SetString(key+".label",_labName+"    ·    "+DateTime.Now.ToString("MM/dd  HH:mm"));
            PlayerPrefs.Save();
            _labSave=-1;
            Toast("已保存至预设 "+(index+1));
        }
        void Exchange(bool import)
        {
            _labSave=-1;
            if (import)
            {
                if (LabOption.Decode(GUIUtility.systemCopyBuffer,out var r)) ChangeDraft(r,"导入的配置");
                else Toast("剪贴板中没有有效的 STL1 配置码，当前规则未改变");
            }
            else { GUIUtility.systemCopyBuffer=LabOption.Encode(_labDraft); Toast("配置码已复制到剪贴板"); }
        }

        void UpdateLab(bool enter)
        {
            bool click=Input.GetMouseButtonDown(0);
            bool back=Input.GetKeyDown(KeyCode.Escape)||Input.GetMouseButtonDown(1);
            bool Hit(Rect r) => r.Contains(_pointer);
            if (_labEdit!=null)
            {
                if (back) { _labEdit=null; _labToast=null; return; }
                // Commit only after consuming all characters from this frame,
                // including a final multiplier suffix typed with Return.
                LabType();
                if (!enter && !click) return;
                if (!CommitLabInput() || !click) return;
            }
            if(back || click && Hit(LabBack)) { _labDrag=null; GoBack(); return; }
            if (_labDrag!=null)
            {
                if (Input.GetMouseButton(0))
                {
                    var track=LabTrack(_labRow);
                    SetLabValue(_labDrag,_labDrag.At((_pointer.x-track.x)/track.width));
                    return;
                }
                _labDrag=null;
            }
            if (click)
            {
                _sound.MenuSound(true);
                for (int i=0;i<LabGroups.Length;i++) if (Hit(Category(i))) { LabGroup(i); return; }
                if (Hit(LabReset)) { ChangeDraft(new LabRules(),"标准规则"); return; }
                if (Hit(LabRandom)) { ChangeDraft(LabPresets.Randomize(_labRandom),"随机规则"); return; }
                if (Hit(LabLibrary)) { LabGroup(Archive); return; }
                if (Hit(LabLaunch)) { LabStart(); return; }
                if (Hit(LabPilot))
                {
                    int d=_pointer.x<LabPilot.center.x?-1:1;
                    do _labPilot=(_labPilot+d+6)%5-1;
                    while (_labPilot>=0 && _labDraft.teams[_labPilot].alliance<0);
                    return;
                }
                if (_labGroup==Archive)
                {
                    for (int i=0;i<5;i++)
                    {
                        if (Hit(LabStore(i,false))) { AccessSlot(i,false); return; }
                        if (Hit(LabStore(i,true))) { AccessSlot(i,true); return; }
                    }
                    if (Hit(LabExchange(true))) Exchange(true);
                    if (Hit(LabExchange(false))) Exchange(false);
                    return;
                }
                if (_labGroup==0)
                {
                    for (int i=0;i<LabPresets.Names.Length;i++)
                        if (Hit(LabPreset(i))) { _labPresetFocus=i; ChangeDraft(LabPresets.Make(i),LabPresets.Names[i]); return; }
                    return;
                }
                if (_labGroup!=9)
                    for (int i=0;i<5;i++) if (Hit(Scope(i))) { _labTeam=i-1; _labToast=null; return; }
                for (int i=0;i<LabRows.Length;i++)
                {
                    if (!Hit(LabLine(i))) continue;
                    _labRow=i;
                    var o=LabRows[i];
                    if (Hit(LabTrack(i)) && o.spec.choices!=null)
                    {
                        var track=LabTrack(i);
                        int j=Mathf.FloorToInt((_pointer.x-track.x)/track.width*o.spec.choices.Length);
                        SetLabValue(o,o.spec.min+j);
                    }
                    else if (Hit(LabTrack(i)) && o.toggle && _pointer.x>=LabTrack(i).xMax-105)
                        SetLabValue(o,_pointer.x>=LabTrack(i).xMax-52?1:0);
                    else if (Hit(LabTrack(i)) && !o.Discrete)
                    {
                        _labDrag=o;
                        var track=LabTrack(i);
                        SetLabValue(o,o.At((_pointer.x-track.x)/track.width));
                    }
                    else if (!o.Discrete && (Hit(LabValue(i)) || _pointer.x<349)) BeginLabInput(o);
                    else LabStep(o,_pointer.x>=602 && _pointer.x<644?-1:1);
                    return;
                }
            }
            int groupDelta=Input.GetKeyDown(KeyCode.PageDown) || Input.GetKeyDown(KeyCode.Tab)?1:Input.GetKeyDown(KeyCode.PageUp)?-1:0;
            if (Mathf.Abs(Input.mouseScrollDelta.y)>.01f) groupDelta=Input.mouseScrollDelta.y<0?1:-1;
            if (groupDelta!=0) { LabGroup((_labGroup+groupDelta+LabGroups.Length)%LabGroups.Length); return; }
            if (Input.GetKeyDown(KeyCode.Space)) { LabStart(); return; }
            if (_labGroup==0)
            {
                int shift=Input.GetKeyDown(KeyCode.LeftArrow)?-1:Input.GetKeyDown(KeyCode.RightArrow)?1:
                          Input.GetKeyDown(KeyCode.UpArrow)?-2:Input.GetKeyDown(KeyCode.DownArrow)?2:0;
                int count=LabPresets.Names.Length;
                if (shift!=0) _labPresetFocus=_labPresetFocus<0?0:(_labPresetFocus+shift+count)%count;
                if (enter)
                {
                    _labPresetFocus=Math.Max(_labPresetFocus,0);
                    ChangeDraft(LabPresets.Make(_labPresetFocus),LabPresets.Names[_labPresetFocus]);
                }
                return;
            }
            if (LabRows.Length==0) return;
            int drow=Input.GetKeyDown(KeyCode.DownArrow)?1:Input.GetKeyDown(KeyCode.UpArrow)?-1:0;
            _labRow=(_labRow+drow+LabRows.Length)%LabRows.Length;
            var row=LabRows[_labRow];
            if (Input.GetKeyDown(KeyCode.LeftArrow)) LabStep(row,-1);
            if (Input.GetKeyDown(KeyCode.RightArrow)) LabStep(row,1);
            if (enter) { if (row.Discrete) LabStep(row,1); else BeginLabInput(row); }
        }
    }
}
