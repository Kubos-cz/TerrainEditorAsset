using System.Collections.Generic;

namespace TerrainEditor
{
    /// <summary>
    /// A station (docs/RailNetwork.md section 10): stops grouped as platforms under one name. A line stop on a
    /// station sends each train to a free platform. Held by <see cref="RailLines"/>; no GameObject.
    /// </summary>
    public sealed class TrackStation
    {
        public int Id;
        public string Name;
        public readonly List<TrackStop> Platforms = new List<TrackStop>();
    }
}
