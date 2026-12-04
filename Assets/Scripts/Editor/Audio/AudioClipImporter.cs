using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Import settings for clips under Assets/Audio, by file-name prefix (docs/SoundSystem.md section 11.4):
    /// UI_ and Sfx_ decompressed PCM mono, Loop_ decompressed Vorbis mono, Amb_ compressed in memory,
    /// Music_ streamed.
    /// </summary>
    public class AudioClipImporter : AssetPostprocessor
    {
        internal struct Settings
        {
            public AudioClipLoadType loadType;
            public AudioCompressionFormat format;
            public float quality;
            public bool mono, preload, background;
        }

        /// <summary>The settings for a file name, or null when the prefix is not one of ours.</summary>
        internal static Settings? For(string fileName)
        {
            if (fileName.StartsWith("UI_") || fileName.StartsWith("Sfx_"))
                return new Settings { loadType = AudioClipLoadType.DecompressOnLoad, format = AudioCompressionFormat.PCM, quality = 1f, mono = true, preload = true };
            if (fileName.StartsWith("Loop_"))
                return new Settings { loadType = AudioClipLoadType.DecompressOnLoad, format = AudioCompressionFormat.Vorbis, quality = 0.7f, mono = true, preload = true };
            if (fileName.StartsWith("Amb_"))
                return new Settings { loadType = AudioClipLoadType.CompressedInMemory, format = AudioCompressionFormat.Vorbis, quality = 0.6f, preload = true, background = true };
            if (fileName.StartsWith("Music_"))
                return new Settings { loadType = AudioClipLoadType.Streaming, format = AudioCompressionFormat.Vorbis, quality = 0.6f, preload = false, background = true };
            return null;
        }

        private void OnPreprocessAudio()
        {
            if (!assetPath.Replace('\\', '/').StartsWith("Assets/Audio/")) return;
            Settings? s = For(Path.GetFileName(assetPath));
            if (s == null) return;
            var importer = (AudioImporter)assetImporter;
            Apply(importer, s.Value);
        }

        internal static void Apply(AudioImporter importer, Settings s)
        {
            importer.forceToMono = s.mono;
            importer.loadInBackground = s.background;
            AudioImporterSampleSettings ss = importer.defaultSampleSettings;
            ss.loadType = s.loadType;
            ss.compressionFormat = s.format;
            ss.quality = s.quality;
            ss.preloadAudioData = s.preload;
            importer.defaultSampleSettings = ss;
        }

        /// <summary>True when the importer already has the settings of its prefix (for the self-test).</summary>
        internal static bool Matches(AudioImporter importer, string fileName, out string problem)
        {
            problem = null;
            Settings? want = For(fileName);
            if (want == null) { problem = "unknown prefix"; return false; }
            Settings s = want.Value;
            AudioImporterSampleSettings ss = importer.defaultSampleSettings;
            if (ss.loadType != s.loadType) problem = $"loadType {ss.loadType}";
            else if (ss.compressionFormat != s.format) problem = $"format {ss.compressionFormat}";
            else if (importer.forceToMono != s.mono) problem = $"mono {importer.forceToMono}";
            else if (ss.preloadAudioData != s.preload) problem = $"preload {ss.preloadAudioData}";
            return problem == null;
        }
    }
}
