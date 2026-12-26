using System;
using System.Collections;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        // Alternate laboratory presets and normal play in one process. A
        // returned match should be collectible without entering another one.
        internal static IEnumerator CycleProbe(int rounds)
        {
            var g=_instance;
            var frame=new WaitForEndOfFrame();
            var shortWait=new WaitForSecondsRealtime(.15f);
            int baselineSources=0, baselineSurfaces=0, retained=0;
            if (rounds>=11)
            {
                g.OpenLab();
                g.ChangeDraft(new LabRules(),"标准规则");
                int fields=0;
                for (int group=0; group<LabGroups.Length; ++group)
                {
                    g.LabGroup(group);
                    fields+=g.LabRows.Length;
                    for (int i=0; i<g.LabRows.Length; ++i)
                    {
                        var row=LabLine(i);
                        if (row.yMax>383 || !row.Contains(LabValue(i).center) || !row.Contains(LabTrack(i).center))
                            PlayCheck.Fail("Unreachable setting "+g.LabRows[i].Key);
                    }
                    if (group==1)
                    {
                        g._labRow=1;
                        g.BeginLabInput(LabOption.Named["start"]);
                        g.AppendLabText("1"+new string('0',100));
                        yield return new WaitForSecondsRealtime(2.3f);
                        if (!g.CommitLabInput()) PlayCheck.Fail("Long input preview");
                    }
                    yield return frame;
                }
                if (fields!=LabOption.All.Count) PlayCheck.Fail("Missing setting in lab");
                Debug.Log($"QA lab pages={LabGroups.Length} displayed fields={fields}");
                g.GoBack();
            }
            for (int round=0; round<rounds; ++round)
            {
                int preset=round%(LabPresets.Names.Length+1)-1;
                bool lab=preset>=0;
                if (lab)
                {
                    g.OpenLab();
                    g.ChangeDraft(LabPresets.Make(preset),LabPresets.Names[preset]);
                    g.LabStart();
                }
                else g.BeginRound(-1);
                while (g._page==Page.Launch) yield return null;
                if (g._page!=Page.Match || g._table.InLab!=lab || (g._battle.lab!=null)!=lab)
                { PlayCheck.Fail("Cycle launch or session isolation"); yield break; }
                g.SetSpeedIndex(3);
                while (g._battle.tick<85 && !g.ShowingResults) yield return null;
                g.TogglePause();
                int tick=g._battle.tick;
                float offset=g._table.offset;
                if (g.Rows!=(lab ? 5 : 4)) PlayCheck.Fail("Cycle pause options");
                g.SelectRow(2);
                g.ConfirmRow();
                yield return shortWait;
                g.GoBack();
                if (!g._paused || g._battle.tick!=tick || g._table.offset!=offset)
                    PlayCheck.Fail("Cycle advanced during guide");
                if (lab)
                {
                    g.SelectRow(4);
                    g.ConfirmRow();
                    yield return frame;
                    if (!g.ShowingResults) PlayCheck.Fail("Cycle settlement");
                    g._resultsElapsed=Results.PageDuration*(round%3)+.65f;
                    yield return shortWait;
                }
                var battle=new WeakReference(g._battle);
                var table=new WeakReference(g._table);
                g.ReturnHome();
                yield return frame;
                yield return frame;
                if (g._battle!=null || g._table!=null || g._labSession!=null || g._page!=Page.Title)
                    PlayCheck.Fail("Cycle return");
                // Only force GC in this opt-in test. Some Mono runtimes can
                // retain a recent local on the native stack for an extra frame.
                GC.Collect();
                if (battle.IsAlive || table.IsAlive) retained++;
                int sources=Resources.FindObjectsOfTypeAll<AudioSource>().Length;
                int surfaces=Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
                if (round==0) { baselineSources=sources; baselineSurfaces=surfaces; }
                if (sources>baselineSources || surfaces>baselineSurfaces+2)
                    PlayCheck.Fail("Growing audio or render resource count");
                Debug.Log($"QA cycle={round+1} preset={preset} battleHeld={battle.IsAlive} tableHeld={table.IsAlive} voices={sources} surfaces={surfaces} bytes={GC.GetTotalMemory(false)}");
            }
            if (retained==rounds && rounds>=3) PlayCheck.Fail("Menu retained the last round in every cycle");
            PlayCheck.controlsComplete=true;
            Debug.Log($"QA cycles complete count={rounds} retained={retained}");
        }

        // Exercise the real save/load path with a unique, short-lived key
        // prefix. Neither player presets nor the clipboard are touched.
        void CheckLabArchive()
        {
            string savedKey = _labKey;
            _labKey = savedKey + "QA." + Guid.NewGuid().ToString("N") + ".";
            try
            {
                for (int i=0; i<5; ++i)
                {
                    ChangeDraft(LabPresets.Make(i), LabPresets.Names[i]);
                    AccessSlot(i, true);
                }
                for (int i=0; i<5; ++i)
                {
                    AccessSlot(i, false);
                    if (LabOption.Encode(_labDraft)!=LabOption.Encode(LabPresets.Make(i)))
                        PlayCheck.Fail("Lab archive slot " + i);
                }
                string original=PlayerPrefs.GetString(_labKey+2);
                ChangeDraft(LabPresets.Make(8),LabPresets.Names[8]);
                AccessSlot(2,true);
                if (_labSave!=2 || PlayerPrefs.GetString(_labKey+2)!=original)
                    PlayCheck.Fail("Preset overwritten without confirmation");
                _labUntil=Time.unscaledTime-1;
                AccessSlot(2,true);
                if (PlayerPrefs.GetString(_labKey+2)!=original)
                    PlayCheck.Fail("Expired preset confirmation");
                AccessSlot(2,true);
                ChangeDraft(new LabRules(),"");
                AccessSlot(2,false);
                string code=LabOption.Encode(_labDraft);
                if (code!=LabOption.Encode(LabPresets.Make(8))) PlayCheck.Fail("Confirmed preset overwrite");
                PlayerPrefs.SetString(_labKey+1,"STL1|gunRate=NaN");
                AccessSlot(1,false);
                if (LabOption.Encode(_labDraft)!=code) PlayCheck.Fail("Invalid save replaced the draft");
            }
            finally
            {
                for (int i=0; i<5; ++i)
                {
                    PlayerPrefs.DeleteKey(_labKey+i);
                    PlayerPrefs.DeleteKey(_labKey+i+".label");
                }
                _labKey=savedKey;
                PlayerPrefs.Save();
            }
        }

        internal static IEnumerator DuelProbe()
        {
            var g=_instance;
            g.OpenLab();
            g.CheckLabArchive();
            g.ChangeDraft(new LabRules(),"");
            g._labTeam=2;
            string maximum="1"+new string('0',100);
            g.BeginLabInput(LabOption.Named["start"]);
            g.AppendLabText(maximum);
            if (!g.CommitLabInput() || g._labDraft.teams[2].start!=LabRules.Maximum)
                PlayCheck.Fail("Full numeric entry was truncated");
            g.BeginLabInput(LabOption.Named["start"]);
            g.PasteLabText(new string('0',LabOption.MaxInputLength)+"1");
            if (g.CommitLabInput() || g._labDraft.teams[2].start!=LabRules.Maximum)
                PlayCheck.Fail("Oversized paste committed");
            g.PasteLabText("1"+new string('0',60));
            if (!g.CommitLabInput() || g._labDraft.teams[2].start!=1e60)
                PlayCheck.Fail("Long paste was lost");
            g.SetLabValue(LabOption.Named["start"],16);
            g.BeginLabInput(LabOption.Named["start"]);
            g.AppendLabText("1e101\r");
            if (g.CommitLabInput() || g._labDraft.teams[2].start!=16) PlayCheck.Fail("Out-of-bounds input");
            g._labReplace=true;
            g.AppendLabText("120\b.5T\r");
            g._labReplace=true; // Ctrl+A before Return should not cancel the edit.
            if (!g.CommitLabInput() || g._labDraft.teams[2].start!=12.5e12 || g._labDraft.teams[0].start!=16)
                PlayCheck.Fail("Lab selection or numeric editing");
            g._labTeam=-1;
            g.SetLabValue(LabOption.Named["alliance"],-1);
            g.LabStart();
            if (g._page!=Page.Lab || g._labGroup!=13) PlayCheck.Fail("Started an empty match");
            var rules=g._labDraft;
            rules.teams[1].alliance=rules.teams[2].alliance=1;
            g.LabStart();
            if (g._page!=Page.Lab) PlayCheck.Fail("Started without an opponent");
            rules.teams[2].alliance=2;
            rules.lightRate=0;
            rules.winMode=2;
            rules.teams[1].lightsNeeded=1;
            rules.teams[1].levelBalls=3;
            foreach (var team in rules.teams) { team.ammo=team.balls=0; team.decay=0; }
            rules.teams[1].ammo=.125;
            rules.teams[1].gunRate=0;
            rules.teams[2].shield=.25;
            g._sound.Levels(8,8);
            g.LabStart();
            yield return new WaitForSecondsRealtime(.55f);
            if (g._battle==null) { PlayCheck.Fail("Missing duel"); yield break; }
            g.SetSpeedIndex(1);
            var b=g._battle;
            var sources=Resources.FindObjectsOfTypeAll<AudioSource>();
            int Playing(string name) => Array.FindAll(sources, s =>
                s && s.clip && s.clip.name==name && s.isPlaying && s.volume>0 && !s.mute).Length;
            int charge=0, launch=0, convergence=0;
            while (b.tick<86)
            {
                charge=Math.Max(charge,Playing("ChargeDouble"));
                launch=Math.Max(launch,Playing("RailShot"));
                convergence=Math.Max(convergence,Playing("Supernova"));
                yield return null;
            }
            Debug.Log($"QA green-blue opening charge={charge} launch={launch} convergence={convergence}");
            if (charge!=1 || launch!=1 || convergence!=1 || b.OpeningTeams!=6)
                PlayCheck.Fail("Opening audio for two teams");
            b.lightPoints.Add(new LightPoint {team=1});
            yield return new WaitForSecondsRealtime(.3f);
            b.bases[1].totals[(int)Skill.Shield]=1e100;
            b.bases[1].totals[(int)Skill.Gun]=1e9;
            b.bases[2].totals[(int)Skill.Storm]=1e8;
            b.bases[2].totals[(int)Skill.Orb]=.125;
            g.TogglePause();
            g.SelectRow(4);
            g.ConfirmRow();
            if (!g.ShowingResults || b.winner!=1) PlayCheck.Fail("Duel settlement");
            yield return new WaitForSecondsRealtime(1.9f);
            g._results.CheckDuel(b);
            g._resultsElapsed=Results.PageDuration+.6f;
            yield return new WaitForSecondsRealtime(2);
            g._resultsElapsed=2*Results.PageDuration+.6f;
            yield return new WaitForSecondsRealtime(2);
            PlayCheck.controlsComplete=true;
            Debug.Log("QA duel complete: slots, edit, invalid launch, opening, upgrade, three reports");
        }
    }

    public sealed partial class Results
    {
        internal void CheckDuel(Battle battle)
        {
            EnsureSnapshot(battle);
            if (!_absent[0] || !_absent[3] || _absent[1] || _absent[2] ||
                _teamOffense[1]!=1e9 || _teamSurvive[0]!=0 || _strBonus[1]!="3" ||
                _strSkillVal[2,(int)Skill.Orb]!="0.125" || _strSkillPct[2,(int)Skill.Orb]!="<0.1%" ||
                _strGlobalShare[2]!="<0.01%" ||
                _rankOrder[0]!=1 || _rankOrder[1]!=2 || _victory!="绿方胜出")
                PlayCheck.Fail("Duel report metrics or ranking");
        }
    }
}
