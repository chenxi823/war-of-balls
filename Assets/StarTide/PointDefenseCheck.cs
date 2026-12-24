#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Tide
{
    public sealed partial class Battle
    {
        internal static void CheckPointDefense()
        {
            const float dt = 1f / 60;
            void Check(bool ok, string label)
            {
                if (!ok) throw new InvalidOperationException("Point defense: " + label);
            }

            var battle = new Battle(617);
            foreach (var b in battle.bases) b.ammo = 0;
            Vector2 Tile(int owner, Vector2 pos)
            {
                int x = (int)(pos.x * GridSize), y = (int)(pos.y * GridSize);
                var bullet = new Shot { team = owner, energy = 100 };
                battle.Visit(y * GridSize + x, bullet, (uint)(owner + 1), 0);
                return new Vector2(x+.5f, y+.5f) / GridSize;
            }

            void CheckOrbRange(BaseState home, int foe, Vector2 axis)
            {
                float r = home.MuzzleRadius;
                // The other threats are closer than the orb, but all outside
                // their own 2R limit. They must not acquire the orb's reach.
                var fringe = Tile(foe, home.p + axis * (2.1f * r));
                Shot Threat(Skill skill, float radius, float reach) => new Shot {
                    team = foe, skill = skill, radius = radius, energy = 100,
                    p = home.p + axis * (reach * r + radius)
                };
                void ExpectLock(Vector2? aim, string reason, int cell = -1)
                {
                    battle.RefreshDefense(home);
                    Check(home.defenseAim == aim && home.defenseCell == cell, reason);
                }
                var gun = Threat(Skill.Gun, GunRadius, 2.15f);
                var filament = Threat(Skill.Snipe, SnipeRadius, 2.2f);
                var storm = Threat(Skill.Storm, StormRadius, 2.25f);
                var ball = Threat(Skill.Orb, .05f, 2.5f);
                ball.p += axis * .0001f;
                battle.shots.Add(ball);
                battle.shots.Add(gun);
                battle.shots.Add(new Shot { team = foe, skill = Skill.Snipe, energy = 100, members = new[] { filament } });
                battle.waves.Add(new Wave { team = foe, members = new[] { storm } });
                ExpectLock(null, "orb outside 2.5R and non-orb threats outside 2R");
                ball.p -= axis * .0002f;
                ExpectLock(ball.p, "orb edge alone initiates defense at 2.5R");
                ball.p += axis * .0002f;
                // Establish a tile lock with all three types of small rounds nearby.
                var land = Tile(foe, home.p + axis * (1.3f * r));
                int square = (int)(land.y * GridSize) * GridSize + (int)(land.x * GridSize);
                filament.p = home.p + axis * (1.5f * r);
                gun.p = home.p + axis * (1.65f * r);
                storm.p = home.p + axis * (1.8f * r);
                ExpectLock(land, "nearest tile before orb entry", square);
                ball.p -= axis * .0002f;
                ExpectLock(ball.p, "orb at 2.5R preempts the tile and all nearer rounds");
                battle.shots.Reverse();
                ExpectLock(ball.p, "orb priority independent of shot order");
                home.ammo = 12e6;
                battle.FireGun(home.team, home);
                Check(battle.shots[battle.shots.Count-1].energy == 15000 && home.ammo == 11985000,
                    "triple energy and cost against an orb beyond 2R");
                home.ammo = 0;
                // The larger orb has the nearer edge despite its more distant centre.
                var closer = Threat(Skill.Orb, .09f, 2.35f);
                battle.shots.Add(closer);
                ExpectLock(closer.p, "nearest eligible orb edge wins");
                closer.energy = 0;
                ExpectLock(ball.p, "retarget surviving orb immediately");
                ball.p += axis * .0002f;
                ExpectLock(land, "restore tile on orb exit", square);
                Tile(home.team, land);
                ball.p -= axis * .0002f;
                ExpectLock(ball.p, "orb reentry preempts nearby pellets");
                ball.energy = 0;
                ExpectLock(filament.p, "retarget nearest sniper on orb depletion");
                ball.energy = 100;
                ball.team = home.team;
                filament.energy = 0;
                ExpectLock(gun.p, "ignore friendly orb and depleted sniper");
                gun.energy = 0;
                ExpectLock(storm.p, "retarget live storm member");
                storm.energy = 0;
                ExpectLock(null, "ignore friendly and depleted threats");
                battle.shots.Clear();
                battle.waves.Clear();
                Tile(home.team, fringe);
            }

            for (int t = 0; t < 4; ++t)
            {
                var home = battle.bases[t];
                int foe = (t+1)%4;
                Check(home.DefenseRadius == 2f * home.rimRadius, "follow current shield radius");
                // Other teams' steps have also decayed this shield. Reset the reference size.
                home.rimRadius = 51f / 480f;
                Check(Mathf.Abs(home.DefenseRadius * 480f - 102f) < .0001f, "2R from core");
                Vector2 axis = t % 2 == 0 ? Vector2.right : Vector2.left;
                // The nearer edge of this outer tile is inside 2R. Its painted
                // centre is just outside, even accounting for the .5 cell in Y.
                Vector2 outside = Tile(foe, home.p + axis * .2125f);
                Check(!battle.NearestThreat(home).HasValue, "ignore outside centre grazing 2R");
                Vector2 inside = Tile(foe, home.p + axis * .2115f);
                Check(battle.NearestThreat(home) == inside, "tile just inside 2R");
                Tile(t, inside);
                Tile(t, outside);
                var shot = new Shot { team = foe, skill = Skill.Gun, radius = GunRadius, energy = 100 };
                battle.shots.Add(shot);
                shot.p = home.p + axis * (2f * home.rimRadius + GunRadius + .0001f);
                Check(!battle.NearestThreat(home).HasValue, "pellet just outside 2R");
                shot.p -= axis * .0002f;
                Check(battle.NearestThreat(home) == shot.p, "pellet enters 2R");
                battle.shots.Clear();
                CheckOrbRange(home, foe, axis);
                double savedShield = home.shield;
                home.shield = 0;
                CheckOrbRange(home, foe, axis);
                home.shield = savedShield;

                Vector2 start = home.dir;
                Vector2 inward = (Vector2.one * .5f - home.p).normalized;
                Vector2 far = Tile(foe, home.p + inward * .225f);
                Check(battle.NearestThreat(home) == null, "outside radius");
                home.rimRadius = MaxRimRadius;
                Check(battle.NearestThreat(home) == far, "expanding shield");
                home.rimRadius = 51f / 480;
                Vector2 near = Tile(foe, home.p + inward * .17f);
                battle.Step(dt);
                float turn = Vector2.SignedAngle(start, inward);
                Check(home.defenseAim == near && Mathf.Abs(Vector2.SignedAngle(start, home.dir) -
                    Mathf.Clamp(turn, -12, 12)) < .01f, "shortest arc and 20x slew");
                for (int i = 0; i < 60; i++) battle.Step(dt);
                Check(Vector2.Dot(home.dir, (near - home.p).normalized) > .999999f, "tracking");
                Tile((t+2)%4, near);
                Check(battle.NearestThreat(home) == near, "hostile recapture");
                Tile(t, near);
                Vector2 release = home.dir;
                battle.Step(dt);
                float step = t == 0 || t == 3 ? .6f : -.6f;
                Check(!home.defenseAim.HasValue && Mathf.Abs(Vector2.SignedAngle(release,home.dir)-step) < .002f,
                    "continuous patrol after clearance");
                Tile(t, far);
            }

            var guard = battle.bases[0];
            battle.commander = 0;
            battle.aimPoint = guard.p + Vector2.left;
            guard.ammo = 500000;
            guard.dir = Vector2.right;
            Tile(1, guard.p + new Vector2(.0155f,.0005f));
            battle.Step(dt);
            Check(guard.defenseAim.HasValue && guard.dir.x > .99f, "override manual aim");
            for (int i = 0; i < 18; i++) battle.Step(dt);
            Check(!guard.defenseAim.HasValue && guard.dir == Vector2.left, "clear inner tile and restore manual aim");

            // Fire through the real defense path, then cross a hostile round
            // inside the guard circle. Skim the border so the hitboxes overlap
            // without either gun leaving its own territory.
            foreach (Skill threat in new[] {Skill.Gun, Skill.Storm})
            {
                battle = new Battle(102);
                guard = battle.bases[0];
                Vector2 center = guard.p + Vector2.right * .15f;
                for (int y = 120; y < 140; ++y)
                    Array.Fill(battle.cells, y < 130 ? 1u : 2u, y*GridSize + 260, 40);
                float offset = threat == Skill.Gun ? .0017f : .0022f;
                Vector2 start = center + new Vector2(.002f, offset);
                Shot incoming;
                if (threat == Skill.Storm)
                {
                    battle.Redeem(1, Skill.Storm, 7200000, Vector2.zero, false);
                    var wave = battle.waves[0];
                    foreach (Shot pellet in wave.members) pellet.energy = 0;
                    incoming = wave.members[360]; // left-moving arc
                    wave.p = start + Vector2.right * wave.radius;
                    incoming.p = start;
                    incoming.energy = 10000;
                    battle.flashes.Clear();
                }
                else
                {
                    battle.SpawnShot(1, Skill.Gun, start, Vector2.left, GunRadius, .6f, 5, 10000);
                    incoming = battle.shots[0];
                }
                guard.dir = Vector2.right;
                guard.ammo = 12e6;
                battle.AimTurret(guard, dt);
                Check(guard.defenseAim == start, "acquire " + threat);
                battle.FireGun(0, guard);
                var outgoing = battle.shots[battle.shots.Count-1];
                Check(outgoing.energy == 15000 && guard.ammo == 12e6 - 15000,
                    "triple energy and cost against " + threat);
                outgoing.p = center - new Vector2(.004f, .0017f);
                battle.StepProjectiles(dt);
                Check(outgoing.p.x > incoming.p.x && incoming.energy > 0 && outgoing.energy > 0 &&
                    battle.flashes.Count == 0, "pass through " + threat + " inside 2R");
            }

            battle = new Battle(177);
            foreach (var b in battle.bases) b.ammo = 0;
            guard = battle.bases[0];
            guard.ammo = 12e6;
            guard.dir = Vector2.right;
            Vector2 invaded = Tile(1, guard.p + new Vector2(.1515f,.0005f));
            int at = (int)(invaded.y * GridSize) * GridSize + (int)(invaded.x * GridSize);
            battle.Step(dt);
            Check(guard.defenseAim == invaded, "target intruding territory");
            for (int i = 0; i < 24 && (battle.cells[at] & 7u) != 1u; ++i) battle.Step(dt);
            Check((battle.cells[at] & 7u) == 1u && !guard.defenseAim.HasValue && guard.defenseCell == -1,
                "release on the exact recapture tick");

            // The same magazine fires a defensive round and, once the threat
            // is gone, a normal round. Only the first one gets the multiplier.
            battle = new Battle(178);
            guard = battle.bases[0];
            guard.ammo = 12e6;
            var tile = Tile(1, guard.p + Vector2.right * .145f);
            battle.AimTurret(guard, dt);
            battle.FireGun(0, guard);
            var boosted = battle.shots[0];
            Check(guard.defenseAim == tile && boosted.energy == 15000 && guard.ammo == 11985000,
                "triple energy and cost against territory");
            Tile(0, tile);
            battle.RefreshDefense(guard);
            double remaining = guard.ammo;
            battle.FireGun(0, guard);
            double normal = remaining * .03 / GunRate;
            Check(!guard.defenseAim.HasValue && boosted.energy == 15000 &&
                battle.shots[1].energy == normal && guard.ammo == remaining - normal,
                "normal cost after release, defensive shot retains power");
            var target = battle.bases[1];
            double shield = target.shield;
            battle.HitBase(boosted, target);
            Check(target.shield == shield - 15000, "defensive round damage on shield");
            Debug.Log("TideChecks: point defense triples damage and cost, then resets on clearance");

            // Green sniper path from the red-corner replay. After the trails
            // expire, a single green pixel must still survive red field smoothing.
            battle = new Battle(6);
            foreach (var b in battle.bases) b.ammo = 0;
            guard = battle.bases[0];
            guard.rimRadius = .10638f;
            for (int y = 275; y < 395; ++y)
            for (int x = 120; x < 250; ++x)
                Tile(0, new Vector2(x+.5f, y+.5f) / GridSize);
            Vector2 fringe = Tile(1, new Vector2(.1555f, .3415f));
            Vector2 remnant = Tile(1, new Vector2(.1845f, .3355f));
            Vector2 first = Tile(1, new Vector2(.1965f, .3285f));
            battle.Step(dt);
            Check(guard.defenseAim == first, "nearest green cell on the sniper path");
            using var surface = new StarFluid();
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            Color32 ReadCell(Vector2 pos)
            {
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = (RenderTexture)surface.Render(battle);
                    int x = (int)(pos.x * GridSize), y = (int)(pos.y * GridSize);
                    pixel.ReadPixels(new Rect(x, GridSize-1-y, 1, 1), 0, 0);
                    return pixel.GetPixels32()[0];
                }
                finally { RenderTexture.active = previous; }
            }
            try
            {
                Color32 c = ReadCell(remnant);
                Check(c.g > c.r + 100, "unselected green cell visible against red");
                Tile(0, first);
                battle.Step(dt);
                Check(guard.defenseAim == remnant, "track last inside centre");
                c = ReadCell(remnant);
                Check(c.g > c.r + 100, "last targeted cell keeps its own colour");
                Tile(0, remnant);
                battle.Step(dt);
                c = ReadCell(remnant);
                Check(!guard.defenseAim.HasValue && guard.defenseCell == -1 && c.r > c.g,
                    "no ghost colour or lock from the outer fringe");
                guard.rimRadius = .108f;
                battle.Step(dt);
                Check(guard.defenseAim == fringe, "outside cells remain live when the shield expands");
                Debug.Log("TideChecks: GPU guard visibility, 2R fringe and immediate release OK");
            }
            finally { UnityEngine.Object.DestroyImmediate(pixel); }
            Debug.Log("TideChecks: point defense OK. Four teams, orb priority at 2.5R, fallback at 2R, 20x slew, gun and storm pass-through, recapture and resume");
        }
    }
}
#endif
