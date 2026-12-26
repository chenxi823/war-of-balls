using System;
using System.Globalization;

namespace Tide
{
    // Each field describes the value in simulation units. The same metadata
    // drives the controls, input validation and versioned preset exchange.
    internal sealed class LabFieldAttribute : Attribute
    {
        internal readonly int group;
        internal readonly string label, hint, unit;
        internal readonly string[] choices;
        internal readonly double min, max, slider;
        public LabFieldAttribute(int group, string label, double max, double min = 0,
            string unit = "", string hint = "", string choices = "", double slider = 0)
        {
            this.group = group;
            this.label = label;
            this.max = max;
            this.min = min;
            this.unit = unit;
            this.hint = hint;
            this.choices = choices.Length == 0 ? null : choices.Split('|');
            this.slider = slider > 0 ? slider : max;
        }
    }

    internal sealed class LabTeam
    {
        const double Max = LabRules.Maximum;
        [LabField(1,"起始弹珠",128,0,"颗", "每方最多持有 128 颗，运动区满时其余弹珠排队等待。", slider:32)] public int balls=3;
        [LabField(1,"新球初值",Max,1,hint:"开局、升级、复活与技能补球均使用此值。")] public double start=16;
        [LabField(1,"内槽倍率",Max,0,"×")] public double inner=2;
        [LabField(1,"中槽倍率",Max,0,"×")] public double middle=4;
        [LabField(1,"外槽倍率",Max,0,"×")] public double outer=8;
        [LabField(1,"数值与物理独立",1,hint:"体积和气流按原版倍率变化，数值可以继续暴涨。")] public bool independent;
        [LabField(1,"补球继承比例",1,0,"%","补球取新球初值与上次落球继承值中较高者。")] public float inherit;
        [LabField(1,"发射间隔",60,0,"秒","按弹珠台模拟时间计算。共享发射口按最快档出球，慢速阵营单独冷却。",slider:1)] public float interval=.1f;

        [LabField(2,"碰钉倍率",Max,0,"×","每次撞到弹钉时乘这个数。")] public double pinFactor=1;
        [LabField(2,"暴击概率",1,0,"%")] public float crit;
        [LabField(2,"暴击额外倍率",Max,0,"×")] public double critFactor=100;
        [LabField(2,"连击倍率",Max,0,"×","连续回流时逐次叠加，填 1 关闭奖励。")] public double combo=1;
        [LabField(2,"自动增长间隔",3600,0,"秒","填 0 关闭自动增长。",slider:30)] public float autoSeconds;
        [LabField(2,"自动增长倍率",Max,0,"×")] public double autoFactor=2;
        [LabField(2,"回流分裂概率",1,0,"%","通过倍率槽时有机会额外复制一颗。")] public float split;
        [LabField(2,"同色碰撞融合",2,choices:"关闭|数值相加|数值相乘")] public int merge;

        [LabField(3,"固定球径",1,hint:"锁定基础尺寸，仍可用尺寸倍率调整。")] public bool fixedSize;
        [LabField(3,"尺寸倍率",5,.1,"×","实际直径仍受槽道宽度限制。")] public float size=1;
        [LabField(3,"重力",10000,0,slider:3000)] public float gravity=312.5f;
        [LabField(3,"中央气流",30,0,"%",slider:10)] public float wind=1;
        [LabField(3,"碰撞弹性",10,0,"%",slider:5)] public float bounce=1;
        [LabField(3,"弹珠互撞",1)] public bool collide=true;
        [LabField(3,"成长阶段起点",24.5,0,"分","仅提前气流与尺寸曲线，不改变战场计时。")] public float phase;

        [LabField(4,"初始护盾",Max)] public double shield=125e6;
        [LabField(4,"护盾上限",Max)] public double maxShield=Max;
        [LabField(4,"护盾每秒恢复",Max)] public double regen;
        [LabField(4,"护盾自然衰减",100,0,"×","填 0 关闭护盾衰减。",slider:5)] public float decay=1;
        [LabField(4,"护盾半径",10,0,"×","外缘最多延伸至战场边界。",slider:2)] public float rim=1;
        [LabField(4,"炮台转速",100,-100,"×","负值反向，填 0 停止巡航。")] public float rotation=1;
        [LabField(4,"自动近防",1)] public bool defense=true;
        [LabField(4,"近防范围",20,0,"×",slider:4)] public float defenseRange=1;

        [LabField(5,"初始弹药",Max)] public double ammo=500000;
        [LabField(5,"无限弹药",1,hint:"射击不扣库存，单发威力仍由弹药量与消耗比例决定。")] public bool infiniteAmmo;
        [LabField(5,"机枪射速",1000,0,"发/秒")] public float gunRate=36;
        [LabField(5,"单发消耗比例",1,0,"%","原版为 1/2400，可直接输入分数。",slider:.01)] public double gunCost=1d/2400;
        [LabField(5,"同时开火数",7,1,"管")] public int barrels=1;
        [LabField(5,"子弹速度",4,.1,"×")] public float gunSpeed=1;
        [LabField(5,"散射角度",20,0,"×")] public float spread=1;
        [LabField(5,"近防火力",20,0,"×","近防开火的威力和耗弹同步变化。")] public float defensePower=3;

        [LabField(6,"风暴威力",Max,0,"×")] public double stormPower=1;
        [LabField(6,"机枪补给",Max,0,"×")] public double gunPower=1;
        [LabField(6,"护盾补给",Max,0,"×")] public double shieldPower=1;
        [LabField(6,"大球血量",Max,0,"×")] public double orbPower=1;
        [LabField(6,"狙击威力",Max,0,"×")] public double snipePower=1;
        [LabField(6,"狙击穿透",100,0,"×","拦截机枪与风暴时，狙击的血量消耗除以此值。0 表示首次拦截即停止。")] public float pierce=1;
        [LabField(6,"反弹保留血量",3,0,"%","适用于机枪和风暴，超过 100% 时撞墙会增强弹体。")] public float retention=.8f;
        [LabField(6,"大球吸收敌弹",1,0,"%","0 按原规则扣血，非零时将被拦截的敌弹按比例转化为大球血量。")] public float drain;

        [LabField(7,"风暴弹数",1440,1,"颗")] public int stormCount=720;
        [LabField(7,"风暴持续时间",3,.1,"×")] public float stormLife=1;
        [LabField(7,"风暴速度",3,.1,"×")] public float stormSpeed=1;
        [LabField(7,"风暴弯曲程度",3,-3,"×")] public float stormCurve=1;
        [LabField(7,"狙击弹数",240,1,"颗")] public int snipeCount=120;
        [LabField(7,"狙击蓄力",30,0,"秒","开场齐射单独计算。",slider:6)] public float charge=2.4f;
        [LabField(7,"狙击速度",4,.1,"×")] public float snipeSpeed=1;
        [LabField(7,"狙击持续时间",4,.1,"×")] public float snipeLife=1;
        [LabField(7,"狙击衰减",1)] public bool snipeDecay=true;

        [LabField(8,"大球速度",5,.1,"×")] public float orbSpeed=1;
        [LabField(8,"大球半径",5,.1,"×")] public float orbSize=1;
        [LabField(8,"存在时间",600,0,"秒","填 0 永久存在，血量耗尽仍会消失。",slider:120)] public float orbLife=36;
        [LabField(8,"吞噬门槛",100000,1,"倍","达到另一颗敌球血量的指定倍数即可吞噬。",slider:100)] public float overrun=50;
        [LabField(8,"碰撞损耗",1,0,"%")] public float orbLoss=.8f;
        [LabField(8,"吞噬成长",1,0,"%","0 按原规则扣血，非零时吸收被吞噬大球的血量。")] public float absorb;
        [LabField(8,"同色大球合体",1)] public bool orbMerge;
        [LabField(8,"分裂概率",1,0,"%","撞墙或击破护盾时有机会分裂。")] public float orbSplit;
        [LabField(8,"引力强度",5,0,"×","吸引附近的敌方子弹，填 0 关闭。")] public float attraction;

        [LabField(10,"最短释放延迟",120,0,"秒",slider:10)] public float delayMin=2;
        [LabField(10,"最长释放延迟",120,0,"秒",slider:10)] public float delayMax=4;
        [LabField(10,"重复释放",32,1,"次")] public int repeats=1;
        [LabField(10,"一次触发全部",1,hint:"同时释放所有权重不为 0 的技能。")] public bool allSkills;
        [LabField(10,"风暴权重",1000,slider:10)] public float stormWeight=1;
        [LabField(10,"机枪权重",1000,slider:10)] public float gunWeight=1;
        [LabField(10,"护盾权重",1000,slider:10)] public float shieldWeight=1;
        [LabField(10,"大球权重",1000,slider:10)] public float orbWeight=1;
        [LabField(10,"狙击权重",1000,slider:10)] public float snipeWeight=1;

        [LabField(11,"初始领土范围",16,0,"×",slider:4)] public float territory=1;
        [LabField(11,"普攻每格消耗",Max)] public double gunTileCost=1;
        [LabField(11,"技能每格消耗",Max)] public double skillTileCost=8;
        [LabField(11,"夺一格回盾",Max)] public double tileHeal;
        [LabField(11,"领土每秒供盾",Max,hint:"按本方占地比例获得，此值为占据全图时的每秒收益。")] public double territoryShield;
        [LabField(11,"领土每秒供弹",Max,hint:"按本方占地比例获得，此值为占据全图时的每秒收益。")] public double territoryAmmo;
        [LabField(11,"领土影响倍率",2,choices:"关闭|弱者补偿|强者恒强")] public int growthMode;
        [LabField(11,"额外成长加成",10000,0,"×","影响领土成长奖励与升级奖励中的倍率。",slider:10)] public float growthBonus=1;
        [LabField(12,"升级所需光点",1e9,1,"点",slider:12000)] public int lightsNeeded=6000;
        [LabField(12,"升级奖励",4,choices:"新增弹珠|护盾|弹药|成长倍率|随机技能")] public int reward;
        [LabField(12,"升级增加弹珠",128,0,"颗",slider:10)] public int levelBalls=1;
        [LabField(12,"升级奖励数值",Max,hint:"用于升级奖励中的护盾、弹药或随机技能。")] public double levelAmount=1e6;
        [LabField(13,"所属联盟",3,-1,choices:"不参战|联盟 A|联盟 B|联盟 C|联盟 D",hint:"同一联盟互不伤害。切换上方阵营可单独选队或关闭参战。")] public int alliance;
        [LabField(13,"复活次数",1000000,-1,"次","填 -1 无限复活，填 0 禁止复活。",slider:10)] public int revives=1;
        [LabField(13,"复活转盾比例",1000,0,"%",slider:2)] public float reviveFactor=.5f;
        [LabField(13,"亡语大球",1)] public bool deathOrb=true;
        [LabField(13,"淘汰继承",1,hint:"淘汰敌方时接管其弹珠和弹药。")] public bool loot;
    }

    internal sealed class LabRules
    {
        public const double Maximum=1e100;
        const string Skills="风暴|机枪|护盾|大球|狙击";
        internal readonly LabTeam[] teams = { new(), new() {alliance=1}, new() {alliance=2}, new() {alliance=3} };
        [LabField(9,"第一格",4,choices:Skills)] public int belt0;
        [LabField(9,"第二格",4,choices:Skills)] public int belt1=1;
        [LabField(9,"第三格",4,choices:Skills)] public int belt2;
        [LabField(9,"第四格",4,choices:Skills)] public int belt3=3;
        [LabField(9,"第五格",4,choices:Skills)] public int belt4=4;
        [LabField(9,"第六格",4,choices:Skills)] public int belt5=2;
        [LabField(9,"每圈洗牌",1,hint:"自选组合保留技能配比，关闭后锁定排列。")] public bool shuffle=true;
        [LabField(9,"移动速度",50,-50,"×","负值反转，填 0 停止。")] public float beltSpeed=1;
        [LabField(12,"光点开始时间",86400,-1,"秒","-1 等全图占满，0 从开局开始。",slider:120)] public float lightStart=-1;
        [LabField(12,"每秒光点数",3000,0,"点",slider:500)] public float lightRate=50;
        [LabField(13,"对局时限",86400,0,"秒","填 0 不限时，可随时从暂停菜单结算。",slider:3600)] public float limit=2960;
        [LabField(13,"加速掉盾时间",86400,0,"秒","填 0 关闭加速掉盾。",slider:3600)] public float overtime=2380;
        [LabField(13,"到时判胜",3,choices:"综合得分|领土最多|总兑现最高|护盾最多")] public int winMode;
        [LabField(13,"混沌变化间隔",3600,0,"秒","每隔一段时间随机改变一条规则，填 0 关闭。",slider:120)] public float chaos;

        internal static double Cap(double v) => !(v>0) ? 0 : Math.Min(v, Maximum);
        internal static string Format(double v)
        {
            var ci = CultureInfo.InvariantCulture;
            if (v >= 1e15 || v != 0 && Math.Abs(v) < .001) return v.ToString("0.##e0",ci);
            if (v >= 1e12) return (v / 1e12).ToString("0.##",ci)+"T";
            if (v >= 1e9) return (v / 1e9).ToString("0.##",ci)+"B";
            if (v >= 1e6) return (v / 1e6).ToString("0.##",ci)+"M";
            if (v >= 1e3) return (v / 1e3).ToString("0.##",ci)+"K";
            return v.ToString("0.####",ci);
        }
    }
}
