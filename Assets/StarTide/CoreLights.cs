using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    // All durations here are seconds on the 1x match clock. Positions are
    // evaluated from age so a seek needs no particle history.
    internal struct LightPoint
    {
        internal int team;
        internal Vector2 origin, bend;
        internal float age, delay, flight;

        internal Vector2 Position(Vector2 core, float secondsAgo = 0)
        {
            float u = Mathf.Clamp01((age - secondsAgo - delay) / flight);
            float t = u * (.35f + .65f * u);
            return Vector2.Lerp(origin, core, t) + bend * (4f * t * (1f - t));
        }
    }

    public sealed partial class Battle
    {
        internal const int LightsPerSecond = 50;
        internal const int LightsPerLevel = 120 * LightsPerSecond;
        internal readonly List<LightPoint> lightPoints = new(144);
        readonly System.Random _lightRandom;
        double _lightBudget;
        internal bool CollectingLights => lab == null ? MapFull :
            lab.lightRate > 0 && (lab.lightStart < 0 ? MapFull : time >= lab.lightStart * TideGame.BasePace);

        // Sampling only among occupied cells permits immediate light production.
        // Rank selection through the block counts has bounded work even when
        // a single tile is occupied. Empty boards simply skip the birth.
        int LightTile()
        {
            int cell = _lightRandom.Next(cells.Length);
            if ((cells[cell] & 7) != 0) return cell;
            int count = cells.Length - _area[0];
            if (count <= 0 || _labBlocks == null) return -1;
            int rank = _lightRandom.Next(count);
            for (int i = 0; i < _labBlocks.Length; i += 4)
            {
                int n = _labBlocks[i] + _labBlocks[i+1] + _labBlocks[i+2] + _labBlocks[i+3];
                if (rank >= n) { rank -= n; continue; }
                int x = (i / 4 % BlockCount) * BlockSize, y = (i / 4 / BlockCount) * BlockSize;
                for (int row = y; row < y + BlockSize; ++row)
                for (int col = x; col < x + BlockSize; ++col)
                {
                    int tile = row * GridSize + col;
                    if ((cells[tile] & 7) != 0 && rank-- == 0) return tile;
                }
                break;
            }
            return -1;
        }

        void RewardLevel(BaseState home)
        {
            var rules = home.rules;
            home.lastMarbleAward = 0;
            switch (rules?.reward ?? 0)
            {
                case 0:
                    for (int i = 0; i < (rules?.levelBalls ?? 1); i++)
                    {
                        if (Bonus?.Invoke(home.team) != true) break;
                        home.lastMarbleAward++;
                        if (home.awardedMarbles < int.MaxValue) home.awardedMarbles++;
                    }
                    break;
                case 1: AddShield(home, rules.levelAmount); break;
                case 2: home.ammo = LabRules.Cap(home.ammo + rules.levelAmount); break;
                // GrowthFactor reads the level directly for reward 3.
                case 4:
                    Skill skill = PinTable.PickLabSkill(rules, _lightRandom);
                    if ((int)skill >= 0) Redeem(home.team, skill, rules.levelAmount, home.p, false);
                    break;
            }
        }

        void StepLights(float dt)
        {
            float seconds = dt / TideGame.BasePace;
            for (int i = lightPoints.Count - 1; i >= 0; --i)
            {
                var point = lightPoints[i];
                var home = bases[point.team];
                point.age += seconds;
                if (point.age < point.delay + (home.alive ? point.flight : 0f))
                {
                    lightPoints[i] = point;
                    continue;
                }

                int last = lightPoints.Count - 1;
                lightPoints[i] = lightPoints[last];
                lightPoints.RemoveAt(last);
                if (!home.alive) continue;
                home.lastLightTime = time;
                int needed = home.rules?.lightsNeeded ?? LightsPerLevel;
                if (++home.lights >= needed)
                {
                    home.lights = 0;
                    if (home.bonus < int.MaxValue - 1) home.bonus++;
                    home.lastLevelTime = time;
                    AddFlash(home.team, home.p, .11f, .4f);
                    RewardLevel(home);
                }
            }

            // At 1x there are only 30 battle ticks per second. Keep the
            // fractional budget and space even same-tick births 20 ms apart.
            float rate = lab == null ? LightsPerSecond : CollectingLights ? Mathf.Min(lab.lightRate, 3000) : 0;
            _lightBudget += (double)seconds * rate;
            while (_lightBudget >= 1)
            {
                _lightBudget--;
                int cell = LightTile();
                if (cell < 0 || lightPoints.Count >= 10000) continue;
                int team = (int)(cells[cell] & 7) - 1;
                var origin = new Vector2(cell % GridSize + .5f, cell / GridSize + .5f) / GridSize;
                Vector2 delta = bases[team].p - origin;
                // The birth tile determines the recipient, even after a capture.
                lightPoints.Add(new LightPoint
                {
                    team = team, origin = origin, age = (float)(_lightBudget / rate),
                    delay = .5f + (float)_lightRandom.NextDouble(),
                    flight = .28f + .72f * delta.magnitude,
                    bend = new Vector2(-delta.y, delta.x) * (.06f * ((float)_lightRandom.NextDouble() - .5f))
                });
            }
        }
    }
}
