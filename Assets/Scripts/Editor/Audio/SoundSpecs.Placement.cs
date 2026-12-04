namespace TerrainEditor
{
    internal static partial class SoundSpecs
    {
        private static SoundSpec UI(string id, string pattern, float vol, float pitchJitter, int max, float interval) =>
            new SoundSpec { Id = id, Pattern = pattern, Bus = SoundBus.UI, Volume = vol, PitchJitter = pitchJitter, MaxInstances = max, MinInterval = interval, Priority = 64 };

        private static SoundSpec World(string id, string pattern, float vol, float pitchJitter, float max, int inst, float interval) =>
            new SoundSpec { Id = id, Pattern = pattern, Bus = SoundBus.Effects, Spatial = true, Volume = vol, PitchJitter = pitchJitter, Max = max, MaxInstances = inst, MinInterval = interval };

        /// <summary>P2: UI and placement (docs/SoundSystemImplementation.md section 5, task 1).</summary>
        internal static readonly SoundSpec[] Placement =
        {
            UI(SoundIds.UIClick, "UI_Click_*", 0.6f, 0.04f, 2, 0.03f),
            UI(SoundIds.UIToolOn, "UI_ToolOn_*", 0.6f, 0.03f, 1, 0.05f),
            UI(SoundIds.UIToolOff, "UI_ToolOff_*", 0.6f, 0.03f, 1, 0.05f),
            UI(SoundIds.UIWindowOpen, "UI_WindowOpen_*", 0.5f, 0.02f, 1, 0.05f),
            UI(SoundIds.UIWindowClose, "UI_WindowClose_*", 0.5f, 0.02f, 1, 0.05f),
            UI(SoundIds.UIArm, "UI_Arm_*", 0.6f, 0f, 1, 0.05f),
            UI(SoundIds.UIConfirm, "UI_Confirm_*", 0.6f, 0f, 1, 0.05f),
            UI(SoundIds.UIRefuse, "UI_Refuse_*", 0.5f, 0f, 1, 0.25f),

            World(SoundIds.PlaceDefault, "Sfx_Place_Default_*", 0.8f, 0.06f, 50f, 3, 0.04f),
            World("Place.Decoration", "Sfx_Place_Decoration_*", 0.8f, 0.06f, 50f, 3, 0.04f),
            World("Place.Track", "Sfx_Place_Track_*", 0.8f, 0.06f, 50f, 3, 0.04f),
            World("Place.Stop", "Sfx_Place_Stop_*", 0.8f, 0.06f, 50f, 3, 0.04f),
            World("Place.Signal", "Sfx_Place_Signal_*", 0.8f, 0.06f, 50f, 3, 0.04f),
            World(SoundIds.RemoveDefault, "Sfx_Remove_Default_*", 0.7f, 0.06f, 50f, 3, 0.04f),
            World("Remove.Decoration", "Sfx_Remove_Decoration_*", 0.7f, 0.06f, 50f, 3, 0.04f),
            World("Remove.Track", "Sfx_Remove_Track_*", 0.7f, 0.06f, 50f, 3, 0.04f),

            World(SoundIds.TrackPoints, "Sfx_Points_*", 0.8f, 0.04f, 40f, 2, 0.1f),
            World(SoundIds.TrackSignalArm, "Sfx_SignalArm_*", 0.5f, 0.05f, 30f, 3, 0.1f),
            World(SoundIds.TrainCouple, "Sfx_Couple_*", 0.9f, 0.04f, 50f, 2, 0.1f),
            World(SoundIds.TrainUncouple, "Sfx_Uncouple_*", 0.9f, 0.04f, 50f, 2, 0.1f),
            World(SoundIds.BrushRaise, "Sfx_BrushRaise_*", 0.6f, 0.08f, 60f, 2, 0.08f),
            World(SoundIds.BrushLower, "Sfx_BrushLower_*", 0.6f, 0.08f, 60f, 2, 0.08f),
            World(SoundIds.BrushWater, "Sfx_BrushWater_*", 0.6f, 0.08f, 60f, 2, 0.08f),
            new SoundSpec { Id = SoundIds.BrushLoop, Pattern = "Loop_Brush", Bus = SoundBus.Effects, Spatial = true, Loop = true, Volume = 0.4f, Max = 60f, MaxInstances = 1 },
        };
    }
}
