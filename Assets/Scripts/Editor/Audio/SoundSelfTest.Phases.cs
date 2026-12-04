namespace TerrainEditor
{
    public static partial class SoundSelfTest
    {
        static partial void RunLaterPhases()
        {
            RunPlacementChecks();
            RunTrainChecks();
            RunCrashChecks();
            RunMusicChecks();
        }
    }
}
