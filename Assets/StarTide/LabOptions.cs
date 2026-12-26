using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Tide
{
    internal sealed class LabOption
    {
        // Enough for a full 101-digit value on both sides of a fraction.
        internal const int MaxInputLength=256;
        internal static readonly List<LabOption> All = new();
        internal static readonly Dictionary<string, LabOption> Named = new();
        internal static readonly LabRules Defaults = new();
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        readonly FieldInfo field;
        internal readonly LabFieldAttribute spec;
        internal readonly bool global, toggle, integer;
        internal string Key => this.field.Name;
        internal bool Discrete => toggle || spec.choices != null;
        internal bool Percent => spec.unit == "%";
        internal double Scale => Percent ? 100 : 1;

        static LabOption()
        {
            foreach (Type type in new[] { typeof(LabTeam), typeof(LabRules) })
            foreach (var f in type.GetFields(BindingFlags.Public|BindingFlags.Instance))
            {
                var opt = new LabOption(f);
                Named.Add(f.Name,opt);
                All.Add(opt);
            }
        }

        LabOption(FieldInfo f)
        {
            field = f;
            spec = f.GetCustomAttribute<LabFieldAttribute>();
            global = f.DeclaringType == typeof(LabRules);
            toggle = f.FieldType == typeof(bool);
            integer = toggle || f.FieldType == typeof(int);
        }

        object Target(LabRules rules,int team) => global ? rules : rules.teams[Math.Max(0,team)];
        internal double Read(LabRules rules,int team) => Convert.ToDouble(field.GetValue(Target(rules,team)),CI);
        internal bool Mixed(LabRules rules,int team)
        {
            if (team>=0 || global) return false;
            double value=Read(rules,0);
            for (int t=1;t<4;t++) if (Read(rules,t)!=value) return true;
            return false;
        }
        internal void Set(LabRules rules,int team,double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return;
            value=Math.Clamp(value,spec.min,spec.max);
            if (integer) value=Math.Round(value, MidpointRounding.AwayFromZero);
            object result=Convert.ChangeType(value,field.FieldType,CI);
            if (global || team>=0) field.SetValue(Target(rules,team),result);
            else foreach (var side in rules.teams) field.SetValue(side,result);
        }

        internal string Display(double value)
        {
            if (toggle) return value==0 ? "关闭" : "开启";
            if (spec.choices!=null) return spec.choices[(int)(value-spec.min)];
            if (Key=="gunCost" && value==1d/2400) return "1/2400";
            if (Key=="lightStart" && value<0) return "占满后";
            if ((Key=="limit" || Key=="orbLife") && value==0 || Key=="revives" && value<0) return "无限";
            if ((Key=="autoSeconds" || Key=="overtime" || Key=="chaos") && value==0) return "关闭";
            double n=value*Scale;
            string s=n>=1e6 || n!=0 && Math.Abs(n)<.001 ? LabRules.Format(n) : n.ToString("0.####",CI);
            return spec.unit=="×" ? "×"+s : s + spec.unit;
        }

        // Use a logarithmic slider for large inventories and multipliers.
        // The full editable range is always available in the number box.
        bool Log => spec.max==LabRules.Maximum;
        double LogMin => spec.min>=1 ? 0 : -1;
        internal float Position(double value)
        {
            if (Log) return (float)Math.Clamp((Math.Log10(Math.Max(.1,value))-LogMin)/(12-LogMin),0,1);
            return (float)Math.Clamp((value-spec.min)/(spec.slider-spec.min),0,1);
        }
        internal double At(double u)
        {
            u=Math.Clamp(u,0,1);
            if (Log)
            {
                if (u==0) return spec.min;
                double n=Math.Pow(10,LogMin+u*(12-LogMin));
                if (n<10) return Math.Round(n, n<1 ? 2 : 1);
                double step=Math.Pow(10,Math.Floor(Math.Log10(n))-1);
                return Math.Round(n/step)*step;
            }
            double value=spec.min+u*(spec.slider-spec.min);
            return Math.Round(value,integer?0:spec.slider<.1?6:spec.slider<=10?2:1);
        }

        // Move a percentage's decimal point before parsing the double.
        // Multiplying then dividing a rounded binary value by 100 can make
        // two identical per-team ammunition costs compare as different.
        static string ShiftExponent(string number, int shift)
        {
            int e=number.IndexOf('E');
            if (e>=0)
            {
                if (!int.TryParse(number.Substring(e+1),NumberStyles.Integer,CI,out var exp)) return "";
                shift+=exp;
                number=number.Substring(0,e);
            }
            return number+"E"+shift.ToString(CI);
        }

        internal string Editable(double v)
        {
            if (Key=="gunCost" && v==1d/2400) return "1/2400";
            double n=v*Scale;
            if (field.FieldType!=typeof(float))
            {
                string raw=v.ToString("R",CI);
                if (!Percent) return raw;
                if (raw.IndexOf('E')>=0) return ShiftExponent(raw,2);
                return (decimal.Parse(raw,CI)*100m).ToString("G29",CI);
            }
            // Hide binary float noise (e.g. 0.1000000015) only when the
            // shorter text is guaranteed to restore the same setting.
            string brief=n.ToString("G7",CI);
            return Number(brief,out var parsed) && (float)(parsed/Scale)==(float)v
                ? brief : n.ToString("G9",CI);
        }
        static bool Number(string text, out double value)
        {
            if (!double.TryParse(text,NumberStyles.Float,CI,out value) ||
                double.IsNaN(value) || double.IsInfinity(value) || text.IndexOf('\0')>=0) return false;
            // Parsing 1e-500 may succeed as zero. Zero is a special setting
            // (e.g. infinite lifetime), so accept only a genuine zero.
            if (value==0)
                foreach (char ch in text)
                {
                    if (ch=='e' || ch=='E') break;
                    if (ch>='1' && ch<='9') return false;
                }
            return true;
        }

        bool Accepts(double value) =>
            value>=spec.min && value<=spec.max &&
            (!integer || Math.Round(value)==value) &&
            (field.FieldType!=typeof(float) || value==0 || (float)value!=0);

        internal bool TryParse(string text,out double value)
        {
            value=0;
            if (string.IsNullOrWhiteSpace(text) || text.Length>MaxInputLength) return false;
            string s=text.Trim().ToUpperInvariant();
            bool percentSign=s.EndsWith("%",StringComparison.Ordinal);
            if (percentSign)
            {
                if (!Percent) return false;
                s=s.Substring(0,s.Length-1).TrimEnd();
            }
            if (s.Length==0) return false;
            double mul=s[s.Length-1] switch {'K'=>1e3,'M'=>1e6,'B'=>1e9,'T'=>1e12,_=>1};
            if (mul!=1) s=s.Substring(0,s.Length-1);
            string[] parts=s.Split('/');
            if (parts.Length>2 || !Number(parts[0],out double n)) return false;
            if (parts.Length==2)
            {
                if (!Number(parts[1],out double d) || d<=0) return false;
                value=n/d*mul/(percentSign?100:1);
            }
            else if (Percent && field.FieldType==typeof(double) && mul==1 && n!=0)
            {
                if (!Number(ShiftExponent(s,-2),out value)) return false;
            }
            else value=n*mul/Scale;
            return (n==0 || value!=0) && Accepts(value);
        }

        internal static string Encode(LabRules rules)
        {
            var code=new StringBuilder("STL1");
            foreach (var o in All)
            {
                bool mixed=o.Mixed(rules,-1);
                for (int i=0;i<(mixed?4:1);i++)
                {
                    double v=o.Read(rules,i);
                    if (v==o.Read(Defaults,i) && (mixed || !o.Mixed(Defaults,-1))) continue;
                    code.Append('|');
                    if (mixed) code.Append(i);
                    code.Append(o.Key).Append('=').Append(v.ToString("R",CI));
                }
            }
            return code.ToString();
        }

        internal static bool Decode(string code,out LabRules result)
        {
            result=null;
            if (string.IsNullOrEmpty(code) || code.Length>32768) return false;
            string[] entries=code.Trim().Split('|');
            if (entries[0]!="STL1" || entries.Length>All.Count*4+1) return false;
            var candidate=new LabRules();
            var assigned=new Dictionary<LabOption,int>();
            for (int i=1;i<entries.Length;i++)
            {
                var kv=entries[i].Split('=');
                if (kv.Length!=2 || kv[0].Length==0 || !Number(kv[1],out double v)) return false;
                int t=-1;
                if (kv[0][0]>='0' && kv[0][0]<='3') { t=kv[0][0]-'0'; kv[0]=kv[0].Substring(1); }
                if (!Named.TryGetValue(kv[0],out var o) || (o.global && t>=0) || !o.Accepts(v)) return false;
                int mask=t<0?15:1<<t;
                assigned.TryGetValue(o,out int used);
                if ((used&mask)!=0) return false;
                assigned[o]=used|mask;
                o.Set(candidate,t,v);
            }
            result=candidate;
            return true;
        }

        internal static LabRules Copy(LabRules source)
        {
            var copy=new LabRules();
            foreach (var o in All)
                for (int t=0;t<(o.global?1:4);t++) o.Set(copy,t,o.Read(source,t));
            return copy;
        }
    }
}
