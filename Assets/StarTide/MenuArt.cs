using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        private Texture2D _cover, _logo, _rail, _litRail, _glint, _shade, _panorama;
        private readonly Texture2D[] _gems = new Texture2D[4];
        private GUIStyle _letter;
        private static readonly Color Pearl = new Color(.91f, .96f, 1);
        private static readonly Color Mist = new Color(.65f, .77f, .91f);
        private static readonly Color Gold = new Color(1, .84f, .52f);
        private static readonly Color Ink = new Color(.045f, .09f, .17f);
        private static readonly string[] TitleLabels = { "开始游戏", "自动观战", "宇宙实验室", "玩法说明", "游戏设置", "退出游戏" };
        private static readonly string[] PauseLabels = { "继续游戏", "游戏设置", "玩法说明", "返回主菜单", "立即结算实验" };
        private static readonly string[] OptionLabels = { "显示模式", "音乐音量", "音效音量", "开局速度", "粒子特效" };
        private static readonly string[] Rates = { "0.5×", "1×", "2×", "4×" };

        private void CreateMenuArt()
        {
            _cover = Resources.Load<Texture2D>("EclipseCover");
            _logo = Resources.Load<Texture2D>("EclipseLogo");
            _panorama = Resources.Load<Texture2D>("EclipseSky");
            _rail = MakeRail(false);
            _litRail = MakeRail(true);
            _glint = new Texture2D(96, 96, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++)
            {
                float u = Mathf.Abs(x - 47.5f) / 48f, v = Mathf.Abs(y - 47.5f) / 48f;
                float a = Mathf.Max(0, 1 - Mathf.Sqrt(u*u + v*v));
                float rays = Mathf.Pow(1 - Mathf.Min(u,v), 42) * a;
                _glint.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(rays + Mathf.Pow(a,6))));
            }
            _glint.Apply(true,true);
            _shade = new Texture2D(256,1,TextureFormat.RGBA32,false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < 256; x++)
                _shade.SetPixel(x,0,new Color(.005f,.02f,.065f,1 - Mathf.SmoothStep(0,1,x / 255f)));
            _shade.Apply(false,true);
            for(int i = 0; i < 4; i++) _gems[i] = PinView.BuildMarbleTex(144,i);
        }

        private void DisposeFrontEnd()
        {
            DestroyAsset(ref _rail);
            DestroyAsset(ref _litRail);
            DestroyAsset(ref _glint);
            DestroyAsset(ref _shade);
            for (int i = 0; i < 4; i++) DestroyAsset(ref _gems[i]);
        }

        // Precisely cut ends, a fine double rim and a shallow brushed-metal bevel.
        private static Texture2D MakeRail(bool lit)
        {
            const int w = 996, h = 176;
            var tex = new Texture2D(w,h,TextureFormat.RGBA32,true) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[w*h];
            for (int y=0; y<h; y++)
            for (int x=0; x<w; x++)
            {
                float v = y/(h-1f), u=x/(w-1f);
                float l=x-v*38, r=w-1-x-(1-v)*38, edge=Mathf.Min(Mathf.Min(l,r),Mathf.Min(y,h-1-y));
                if (edge < 0) continue;
                float gloss=Mathf.Clamp01(.12f + .63f*v + .19f*Mathf.Sin(u*6f+.35f) + (v>.55f?.1f:0));
                Color c = lit ? Color.Lerp(new Color(.91f,.58f,.21f),new Color(1,.96f,.74f),gloss)
                    : Color.Lerp(new Color(.018f,.049f,.105f,.85f),new Color(.105f,.21f,.34f,.90f),gloss);
                if (edge<3f) c = lit ? Gold : new Color(.49f,.74f,.94f,.53f);
                else if (edge<7f) c=lit ? new Color(.54f,.31f,.13f) : Ink;
                else if (edge<10f) c=lit ? new Color(1,.95f,.77f) : new Color(.21f,.39f,.56f,.65f);
                else if (l<19f || r<19f) c = lit ? new Color(1,.91f,.64f) : new Color(.22f,.49f,.72f,.67f);
                pixels[y*w+x]=c;
            }
            tex.SetPixels32(pixels);
            tex.Apply(true,true);
            return tex;
        }

        private static Color Fade(Color c, float a) { c.a *= Mathf.Clamp01(a); return c; }

        private void Box(Rect r, Color c, Texture2D t = null)
        {
            GUI.color = c;
            GUI.DrawTexture(r, t ? t : _pixelTex);
        }

        private void Word(Rect r, string text, float size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleCenter)
        {
            if (_letter == null)
            {
                _letter = new GUIStyle(GUI.skin.label) {
                    font = _font, alignment = TextAnchor.MiddleCenter, wordWrap = false,
                    clipping = TextClipping.Overflow, margin = new RectOffset(), padding = new RectOffset(),
                    normal = { textColor = Color.white }
                };
            }
            _letter.fontSize = Mathf.Clamp(Mathf.RoundToInt(size * 3), 20, 86);
            _letter.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            _letter.alignment = align;
            var previous = GUI.matrix;
            GUI.matrix = previous * Matrix4x4.TRS(r.position, Quaternion.identity, new Vector3(1f/3,1f/3,1));
            GUI.color = c;
            _tmpContent.text = text;
            GUI.Label(new Rect(0,0,r.width*3,r.height*3), _tmpContent, _letter);
            GUI.matrix = previous;
        }

        private void Stroke(float x, float y, float len, float deg, float width, Color c)
        {
            var m = GUI.matrix;
            GUI.matrix = TideGui.Rotated(m, deg,new Vector2(x,y));
            Box(new Rect(x,y-width*.5f,len,width),c);
            GUI.matrix=m;
        }

        private void Arrow(float x,float y,int sign,Color c)
        {
            Stroke(x,y,5,sign>0?135:45,1.2f,c);
            Stroke(x,y,5,sign>0?-135:-45,1.2f,c);
        }

        private void Spark(float x,float y,float r,Color c)
        {
            Box(new Rect(x-r,y-r,r*2,r*2),c,_glint);
        }

        private void DrawBackdrop()
        {
            var screen = new Rect(0,0,Screen.width,Screen.height);
            if (_battle != null && _panorama)
            {
                GUI.color = new Color(.34f,.43f,.56f);
                GUI.DrawTexture(screen,_panorama,ScaleMode.ScaleAndCrop,false);
                return;
            }
            if (_cover)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(screen, _cover, ScaleMode.ScaleAndCrop);
                // ScaleAndCrop centres the plate. Track the disc inside the
                // marble in the same space, even on an ultrawide monitor.
                float s = Mathf.Max(screen.width/_cover.width,screen.height/_cover.height);
                Vector2 center = screen.center + s * new Vector2(_cover.width*.251f,-_cover.height*.034f);
                float clock = Time.unscaledTime;
                for (int i = 0; i < 38; ++i)
                {
                    float u = Mathf.Repeat(.38197f*i + clock*(.085f+.021f*(i%5)),1);
                    float a = i*2.43f + 2.6f*u + 2*u*u;
                    float r = (198-122*u)*s;
                    Vector2 ring = new Vector2(Mathf.Cos(a),Mathf.Sin(a)*(.34f+.08f*(i%5)));
                    Vector2 pos = center + r*new Vector2(.945f*ring.x+.327f*ring.y,.945f*ring.y-.327f*ring.x);
                    Spark(pos.x,pos.y,s*(3+i%8),Fade(i%3 == 0 ? Gold : Pearl,3.5f*u*(1-u)));
                }
                Box(new Rect(0,0,Screen.width*.58f,Screen.height),Fade(Color.white,.52f),_shade);
            }
            else Box(screen,Ink);
        }

        private void DrawFrontEnd(float scale, float x, float y)
        {
            var bounds = new Rect(-x/scale,-y/scale,Screen.width/scale,Screen.height/scale);
            if (_page == Page.Match)
            {
                if (LabPlaying && _hudVisible) DrawLabNotice();
                if (PageAge < .3f) Box(bounds,Fade(Ink, .72f * (1 - PageAge / .3f)));
                return;
            }
            if (_battle == null)
            {
                float clock = Time.unscaledTime;
                for (int i=0;i<46;i++)
                {
                    float px = (51 + 137.21f*i + clock*(.8f + i%6*.15f))%RefW;
                    float py = (i*71.73f + 9f*Mathf.Sin(clock*.17f+i) + RefH)%RefH;
                    float pulse = .5f+.5f*Mathf.Sin(clock*(.68f+.11f*(i%8))+i*3.72f);
                    Spark(px,py,1.2f+i%5,Fade(i%4==0?Gold:Pearl,.74f*pulse*pulse));
                }
                if (_page == Page.Title || _page == Page.Launch)
                {
                    DrawTitle(clock);
                    float curtain = _page == Page.Launch ? PageAge/.26f : 1-PageAge/.46f;
                    if(curtain>0) Box(bounds,Fade(new Color(.008f,.022f,.06f),curtain));
                    return;
                }
            }
            Box(bounds, new Color(.002f,.013f,.042f,_battle == null?.49f:.71f));
            if (_page == Page.Lab) { DrawLab(); return; }
            DrawDialog();
        }

        private void DrawNowPlaying(float scale, float offX, float offY, string title, float age)
        {
            if (age < 0 || age >= 3f || string.IsNullOrEmpty(title)) return;
            float enter = Mathf.SmoothStep(0, 1, age / .24f);
            float alpha = enter * Mathf.SmoothStep(0, 1, (3f - age) / .35f);
            // Anchor to the window edge even when the playfield is letterboxed.
            float x = 10f - offX / scale - 8f * (1f - enter);
            float y = 6f - offY / scale;
            float width = 80f + 11.5f * title.Length;
            Color saved = GUI.color;
            Box(new Rect(x, y + 1, width, 21), Fade(Color.black, .45f * alpha), _rail);
            Box(new Rect(x, y, width, 21), Fade(Color.white, alpha), _rail);
            for (int i = 0; i < 5; ++i)
            {
                float h = 6f + 2.5f * Mathf.Sin(age * 12f + i * 1.7f) + 1.6f * Mathf.Sin(age * 7f - i);
                Box(new Rect(x + 9f + i * 2.6f, y + 10.5f - .5f * h, 1.55f, h), Fade(Gold, alpha));
            }
            Word(new Rect(x + 25, y, 36, 21), "正在播放", 8.6f, Fade(Mist, alpha));
            Box(new Rect(x + 65, y + 6, .6f, 9), Fade(Gold, .56f * alpha));
            Word(new Rect(x + 70, y, width - 80, 21), title, 11.3f, Fade(Pearl, alpha), true);
            GUI.color = saved;
        }

        private void DrawTitle(float clock)
        {
            if (_logo)
            {
                Box(new Rect(24,32,293,293f*_logo.height/_logo.width),Color.white,_logo);
                float flicker = Mathf.Pow(Mathf.Max(0,Mathf.Cos(clock*1.65f)),14f);
                Spark(175,65,14+flicker*17,Fade(Gold,.44f+flicker*.54f));
            }
            else Word(new Rect(30,45,270,110),"星噬",58,Pearl,true);
            for (int i=0;i<TitleLabels.Length;i++)
                RailButton(Row(i),TitleLabels[i],_selection==i, true);
            bool hover = FullButton.Contains(_pointer);
            Box(FullButton,new Color(.02f,.055f,.105f,.93f));
            Box(MuteButton,new Color(.02f,.055f,.105f,.93f));
            Word(FullButton,Screen.fullScreen?"切换窗口   F11":"切换全屏   F11",9.4f,hover?Gold:Pearl);
            Color bars = MuteButton.Contains(_pointer)?Gold:Pearl;
            for(int i=0;i<4;i++)
            {
                float h = _muted?2:6+4*Mathf.Sin(clock*4+i*2);
                Box(new Rect(719+i*3.45f,26-h*.5f,1.7f,h),bars);
            }
            if (_muted) Stroke(718,32,18,-45,1.3f,Gold);
            Word(new Rect(19,444,218,21),"↑ ↓   选择       Enter   确认       Esc   退出",8.8f,Pearl,false,TextAnchor.MiddleLeft);
            Word(new Rect(728,444,103,21),"v" + Application.version,9.2f,Pearl,false,TextAnchor.MiddleRight);
        }

        private void RailButton(Rect r, string label, bool active, bool spread=false)
        {
            float t = Mathf.SmoothStep(0,1,(Time.unscaledTime-_selectionAt)/.14f);
            if (active && spread) {r.x-=6*t; r.width+=12*t;}
            Box(new Rect(r.x+1,r.y+2,r.width,r.height),Fade(Color.black,.38f),_rail);
            Box(r,Color.white, active?_litRail:_rail);
            Color face = active ? Ink : Pearl;
            Word(r,label,spread?14.8f:13.2f,face,true);
            if (active)
            {
                float d = 23f+1.3f*Mathf.Sin(Time.unscaledTime*3.4f);
                Arrow(r.x+d,r.center.y,1,face);
                Arrow(r.xMax-d,r.center.y,-1,face);
                Spark(r.x + r.width*(.23f+.13f*Mathf.Sin(Time.unscaledTime*.78f)),r.y,12,Fade(Pearl,.76f));
            }
            else if (spread)
            {
                Stroke(r.x+23,r.center.y,23,0,.58f,Fade(Mist,.56f));
                Stroke(r.xMax-46,r.center.y,23,0,.58f,Fade(Mist,.56f));
            }
        }
        private void DrawDialog()
        {
            bool confirm = _page == Page.Quit || _page == Page.Leave;
            float top = confirm ? 148 : 76, height = confirm ? 184 : 328;
            var r = new Rect(222,top,408,height);
            Box(new Rect(219,top+3,414,height+2),new Color(0,0,0,.32f));
            Box(r,new Color(.025f,.066f,.128f,.975f));
            Box(new Rect(222,top,408,1),Fade(Gold,.83f));
            Box(new Rect(222,top+height-1,408,1),Fade(Mist,.44f));
            Box(new Rect(222,top,1,height),Fade(Mist,.31f));
            Box(new Rect(629,top,1,height),Fade(Mist,.31f));
            Spark(426,top,23,Gold);
            string heading = _page switch {
                Page.Pause => "游戏暂停", Page.Settings => "游戏设置",
                Page.Guide => _battle?.lab != null ? "标准玩法" : "玩法说明",
                Page.Teams => "选择阵营", Page.Leave => "返回主菜单", _ => "退出游戏"
            };
            Word(new Rect(236,top+18,380,36),heading,21,Pearl,true);
            Stroke(284,top+37,65,0,.6f,Fade(Gold,.48f));
            Stroke(503,top+37,65,0,.6f,Fade(Gold,.48f));
            if (confirm)
            {
                Word(new Rect(226,top+61,400,23),_page == Page.Quit?"确定退出《星噬》吗？":"当前对局将结束，确定返回主菜单吗？",12,Mist);
                RailButton(Row(0),_page==Page.Quit?"退出游戏":"确认返回",_selection==0);
                RailButton(Row(1),"取消",_selection==1);
                return;
            }

            Color close = BackButton.Contains(_pointer)?Gold:Mist;
            Stroke(604,92,13,45,1.2f,close);
            Stroke(604,101,13,-45,1.2f,close);
            switch (_page)
            {
                case Page.Pause:
                    Word(new Rect(236,129,380,20),(LabPlaying?"宇宙实验室    /    ":"")+(_player < 0?"自动观战":Sides[_player]+"指挥官")+"     /     种子 "+_seed,10,Mist);
                    for(int i=0;i<Rows;i++) RailButton(Row(i),PauseLabels[i],_selection==i);
                    Word(new Rect(236,361,380,21),"空格  继续游戏       F11  切换全屏",9.5f,Mist);
                    break;
                case Page.Teams:
                    Word(new Rect(236,136,380,22),"选择一座炮台，守住最后一片星域",12,Mist);
                    for (int i=0;i<4;i++)
                    {
                        var tile=Row(i);
                        bool active=i==_selection;
                        Color c=SideColors[i];
                        Box(tile,Fade(c,active?.24f:.068f));
                        Box(new Rect(tile.x,tile.yMax-1,tile.width,1),Fade(c,active?1:.38f));
                        if(active) Box(new Rect(tile.x,tile.y,tile.width,1),c);
                        float d=active?76:64;
                        Box(new Rect(tile.center.x-d*.5f,tile.y+41-d*.5f,d,d),Color.white,_gems[i]);
                        Word(new Rect(tile.x,tile.y+73,tile.width,24),Sides[i],14,active?Pearl:c,true);
                    }
                    Word(new Rect(222,319,408,23),"移动鼠标瞄准，左键锁定敌方炮台，右键解除",11,Pearl);
                    Word(new Rect(222,357,408,21),"点击阵营出战     /     ← →  选择      Enter  确认",9.6f,Gold);
                    break;
                case Page.Guide:
                    GuideLine(124,"01   狙击","开场齐射炸出 144 枚碎片，只占地不伤盾。\n飞过一条对角线后开始衰减，两条时伤害减半，三条消散。");
                    GuideLine(158,"02   弹珠","倍率越高，槽口越窄。直径超过四倍槽净宽时加速下坠。\n每圈洗牌，随机一种技能占两格。落球后 2 至 4 秒发动。");
                    GuideLine(192,"03   机枪","近防时转速为平时的 20 倍，伤害和耗弹为 3 倍。\n优先攻击大球，范围为护盾半径的 2.5 倍，其余 2 倍。");
                    GuideLine(226,"04   升级","全图占满后，每秒生成 50 个光点。竖条显示充能百分比。\n核心每吸收 6000 个升一级，左侧增加一颗同色弹珠。");
                    GuideLine(260,"05   复活","每方首次阵亡 2 秒后复活，弹药保留，弹珠重发。\n护盾为重置前球值总和的一半，再次阵亡即淘汰。");
                    GuideLine(294,"06   操作","战场内移动鼠标瞄准，左键锁定敌方，右键解锁。\n移出战场可自动射击。按 1 至 4 调速，Esc 暂停。");
                    RailButton(Row(0),"返回",true);
                    if (_battle?.lab != null)
                        Word(new Rect(230,372,392,20),"本局使用宇宙实验室设置，实际规则以所选方案为准",9.5f,Gold);
                    break;
                case Page.Settings:
                    for(int i=0;i<OptionLabels.Length;i++)
                    {
                        Rect b=Row(i);
                        bool active=_selection==i;
                        Color c=active?Gold:Pearl;
                        Box(b,Fade(active?Gold:Mist,active?.12f:.055f));
                        Word(new Rect(b.x+14,b.y,98,b.height),OptionLabels[i],12,c,active,TextAnchor.MiddleLeft);
                        Arrow(b.x+167,b.center.y,-1,c);
                        Arrow(b.xMax-15,b.center.y,1,c);
                        if(i==1 || i==2)
                        {
                            int value=i==1?_music:_effects;
                            for(int k=0;k<10;k++)
                                Box(new Rect(b.x+185+k*10.6f,b.center.y-4,8,8),Fade(c,k<value && !_muted?.93f:.15f));
                        }
                        else
                        {
                            string value = i == 0 ? (Screen.fullScreen ? "无边框全屏" : "窗口模式")
                                : i == 3 ? Rates[_startSpeed] : ParticleLabels[_particles];
                            Word(new Rect(b.x+175,b.y,122,b.height),value,11.6f,c);
                        }
                    }
                    RailButton(Row(OptionLabels.Length),"完成",_selection==OptionLabels.Length);
                    Word(new Rect(230,372,392,20),_muted?"当前已静音     M  恢复声音":"← →  调整      M  静音      设置自动保存",9.5f,Mist);
                    break;
            }
        }

        private void GuideLine(float y,string title,string body)
        {
            Word(new Rect(246,y,74,40),title,11.4f,Gold,true);
            Word(new Rect(328,y,285,40),body,10.6f,Pearl,false,TextAnchor.MiddleLeft);
        }

        private void DrawReportActions()
        {
            for (int i = 0; i < ReportActions.Length; i++)
            {
                var b = ReportButton(i);
                bool lit = b.Contains(_pointer) || i == CurrentReport;
                Box(b, Color.white, lit ? _litRail : _rail);
                Word(b, ReportActions[i], 10.8f, lit ? Ink : Pearl, true);
                if (i == CurrentReport)
                {
                    float progress = (_resultsElapsed % Results.PageDuration) / Results.PageDuration;
                    Box(new Rect(b.x + 4, b.yMax + 2, (b.width - 8)*progress, 1), Gold);
                }
            }
        }

        private void DrawAim()
        {
            if (_player < 0 || !_hudVisible || _battle.winner != -1) return;
            var home = _battle.bases[_player];
            var col = SideColors[_player];
            if (home.alive)
            {
                Vector2 center = ArenaView.ToCanvas(home.p);
                Arrow(center.x-23,center.y,1,col);
                Arrow(center.x+23,center.y,-1,col);
                Vector2? target = home.defenseAim ?? _battle.aimPoint;
                if (target.HasValue)
                {
                    var point = ArenaView.ToCanvas(target.Value);
                    bool locked=_focusTarget >= 0 && !home.defenseAim.HasValue;
                    float radius=locked?25+1.8f*Mathf.Sin(Time.unscaledTime*4):8;
                    for (int i=0;i<4;i++)
                    {
                        float a = i*90 + (locked?45:0);
                        float x = point.x + radius*Mathf.Cos(a*Mathf.Deg2Rad);
                        float y = point.y + radius*Mathf.Sin(a*Mathf.Deg2Rad);
                        Stroke(x,y,locked?8:4,a+140,1.1f,locked?Gold:Pearl);
                        Stroke(x,y,locked?8:4,a-140,1.1f,locked?Gold:Pearl);
                    }
                }
            }
            if (!home.alive || (!home.defenseAim.HasValue && (PageAge < 5 || _focusTarget >= 0)))
            {
                string caption = home.Reviving ? Sides[_player]+"复活中   ·   弹药保留" :
                    !home.alive ? Sides[_player]+"已淘汰   ·   继续观战" :
                    _focusTarget>=0 ? "已锁定"+Sides[_focusTarget]+"   ·   右键解除" :
                    Sides[_player]+"   ·   移动瞄准   /   左键锁定炮台";
                var band = new Rect(ArenaView.OriginX + ArenaView.Size/2 - 90,8,180,20);
                Box(band, new Color(.01f,.035f,.085f,.89f),_rail);
                Word(band,caption,9.2f,Pearl);
            }
        }
    }
}
