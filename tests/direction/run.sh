#!/bin/bash
# Runs the Unity-independent direction tests under Mono (compiles the real package sources against UnityStubs.cs).
# Also compile-checks the AI Director window (LyricShowWindow.cs) against EditorUiStubs.cs: types and signatures only, the window is never run.
set -e
cd "$(dirname "$0")"
E=../../packages/com.menoustore.lyricparticlelive/Editor
# GPU lyric parity test: extract the REAL LyricTimelineBuilder.Evaluate (+ Direction) from the package source, so the shader's CPU reference
# is compared against the current legacy code and not against a copy. Fails loudly if the source layout changes.
X=$(mktemp -d)
trap 'rm -rf "$X"' EXIT
awk '/public static GlyphPose Evaluate\(LyricGlyph g,float time\)/{on=1} on{print} /static Vector3 Direction\(int n\)/{if(on){exit}}' $E/LyricTimelineBuilder.cs > $X/body.txt
[ "$(wc -l < $X/body.txt)" -ge 40 ] || { echo "could not extract LyricTimelineBuilder.Evaluate"; exit 2; }
{
  echo 'using System; using System.Linq; using UnityEngine; namespace LyricParticleLive {'
  echo 'public sealed class LyricGlyph { public CharacterStyle style; public Vector3 restPosition; public float start, end; public int lineIndex, characterIndex; }'
  echo 'public struct GlyphPose { public Vector3 position, euler, scale; public float opacity, scatter; public float glitch, warp, phase, glow; }'
  echo 'public static class LegacyTimeline {'
  cat $X/body.txt
  echo '}}'
} > $X/LegacyEvaluate.cs
PKG="$E/LyricSong.cs $E/LyricMusicAnalysis.cs $E/LyricManualStyle.cs $E/LyricDirectionJson.cs $E/LyricDirectionSchema.cs $E/LyricMotion.cs $E/LyricDirectionPlanner.cs $E/LyricDirectionPrompt.cs $E/LyricPerformance.cs $E/LyricPerformanceExportPlan.cs \
  $E/LyricGpuModel.cs $E/LyricGpuLayout.cs $E/LyricGpuDemoData.cs $E/LyricParticleFusionModel.cs $E/LyricParticleHdr.cs $E/LyricInkEmission.cs $E/LyricParticleFusionSettings.cs $E/LyricParticleFusionBudget.cs $E/LyricParticleFusionPlanner.cs $E/LyricParticleFusionForecast.cs \
  $E/LyricMoodSchema.cs $E/LyricMoodResolver.cs $E/LyricMoodReview.cs $E/LyricMoodCompare.cs $E/LyricMoodFixPrompt.cs $E/LyricMoodMotion.cs $E/LyricMoodDirector.cs $E/LyricMoodPrompt.cs $E/LyricMoodDemoData.cs $E/LyricSpatialFxModel.cs $E/LyricSpatialFxSettings.cs $E/LyricMoodSpatialFx.cs $E/LyricTypographyModel.cs $E/LyricTypographySettings.cs $E/LyricTypographyLayout.cs $E/LyricTypographyDemoData.cs $E/LyricVisualModel.cs $E/LyricVisualSettings.cs $E/LyricVisualDemoData.cs $E/LyricDustDemoData.cs $E/LyricHdrDemoData.cs $E/LyricShowSchema.cs $E/LyricShowPlanner.cs $E/LyricShowPrompt.cs $E/LyricShowCompose.cs $E/LyricShowGuard.cs $E/LyricShowPreview.cs $E/LyricShowExportPlan.cs $E/LyricCreativeGuide.cs $E/LyricMotionKnowledge.cs $E/LyricMotionKnowledgeSeeds.cs $E/LyricClipChannels.cs $E/LyricExportMetrics.cs"
# AI Director window: compile only (UnityEditor API is stubbed; behaviour in Unity is NOT verified here)
mcs -nowarn:0168,0219,0414,0649,0169 -target:library -out:$X/ui_check.dll UnityStubs.cs EditorUiStubs.cs $X/LegacyEvaluate.cs $PKG $E/LyricLicense.cs $E/LyricShowExporter.cs $E/LyricReadableSize.cs $E/LyricShowWindow.cs $E/LyricShowWindow.Lyrics.cs $E/LyricShowWindow.Guard.cs $E/LyricShowWindow.Style.cs $E/LyricShowWindow.Wishes.cs $E/LyricShowWindow.Song.cs $E/LyricSongSettingsGui.cs $E/LyricMotionKnowledgeWindow.cs $E/LyricShowPreviewWindow.cs $E/LyricGpuLivePreview.cs
echo "ui compile check: LyricShowWindow.cs / LyricShowPreviewWindow.cs / LyricShowExporter.cs / LyricMotionKnowledgeWindow.cs OK"
mcs -nowarn:0168,0219,0414 -out:$X/direction_tests.exe UnityStubs.cs Tests.cs HdrParticleTests.cs InkEmissionTests.cs PromptTests.cs MotionTests.cs PerformanceTests.cs ExportTests.cs GpuLyricTests.cs FusionTests.cs BudgetTests.cs MoodTests.cs PersistenceTests.cs C1bTests.cs ReviewTests.cs CompareTests.cs SpatialFxTests.cs SpatialFxMoodTests.cs TypographyTests.cs VisualTests.cs ShowTests.cs ComposeTests.cs GuardTests.cs MotionEngineTests.cs ShowExportTests.cs CreativeGuideTests.cs MotionKnowledgeTests.cs ColorFollowTests.cs OptimizeTests.cs LineTimingTests.cs PasteLyricsTests.cs ManualStyleTests.cs WishesTests.cs $X/LegacyEvaluate.cs $PKG
# Targeted mode is useful for stacked PR development. Default mode still runs all tests.
if [ "${MOTION_LIBRARY_ONLY:-0}" = "1" ]; then
  LANG=C.UTF-8 MONO_IOMAP=all mono $X/direction_tests.exe --motion-library-only
else
  LANG=C.UTF-8 MONO_IOMAP=all mono $X/direction_tests.exe
fi
