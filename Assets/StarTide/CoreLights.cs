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
                if (++home.lights == LightsPerLevel)
                {
                    home.lights = 0;
                    home.bonus++;
                    home.lastLevelTime = time;
                    AddFlash(home.team, home.p, .11f, .4f);
                    Bonus?.Invoke(home.team);
                }
            }

            // At 1x there are only 30 battle ticks per second. Keep the
            // fractional budget and space even same-tick births 20 ms apart.
            _lightBudget += (double)seconds * LightsPerSecond;
            while (_lightBudget >= 1)
            {
                _lightBudget--;
                int cell = _lightRandom.Next(cells.Length);
                int team = (int)(cells[cell] & 7) - 1;
                var origin = new Vector2(cell % GridSize + .5f, cell / GridSize + .5f) / GridSize;
                Vector2 delta = bases[team].p - origin;
                // The birth tile determines the recipient, even after a capture.
                lightPoints.Add(new LightPoint
                {
                    team = team, origin = origin, age = (float)(_lightBudget / LightsPerSecond),
                    delay = .5f + (float)_lightRandom.NextDouble(),
                    flight = .28f + .72f * delta.magnitude,
                    bend = new Vector2(-delta.y, delta.x) * (.06f * ((float)_lightRandom.NextDouble() - .5f))
                });
            }
        }
    }
}
