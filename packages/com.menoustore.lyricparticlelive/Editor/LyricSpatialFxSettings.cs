using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Kept in its own file named after the class (see LyricParticleFusionSettings): Unity binds a ScriptableObject asset to the MonoScript of the
    // file with the same name. Editor-side settings asset of the Spatial FX output. Lives in the Editor folder like LyricSong.
    public class LyricSpatialFxSettings : ScriptableObject
    {
        // Output length in seconds. 0 = the length of the LyricPerformance when one is selected, otherwise the end of the last event.
        public float songDuration;
        public List<LyricSpatialFxEvent> events = new List<LyricSpatialFxEvent>();

        public static LyricSpatialFxSettings CreateDemo()
        {
            var s = CreateInstance<LyricSpatialFxSettings>();
            s.name = "SpatialFxSettings";
            s.songDuration = LyricSpatialFxDemoData.DemoDuration;
            s.events.AddRange(LyricSpatialFxDemoData.Create());
            return s;
        }

        public LyricSpatialFxPlan Plan(LyricPerformance performance) { return LyricSpatialFxPlanner.Plan(events, performance, songDuration); }
    }
}
