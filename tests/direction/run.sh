#!/bin/bash
# Runs the Unity-independent direction tests under Mono (compiles the real package sources against UnityStubs.cs).
set -e
cd "$(dirname "$0")"
E=../../packages/com.menoustore.lyricparticlelive/Editor
mcs -nowarn:0168,0219,0414 -out:/tmp/direction_tests.exe UnityStubs.cs Tests.cs PromptTests.cs MotionTests.cs PerformanceTests.cs ExportTests.cs OptimizeTests.cs \
  $E/LyricSong.cs $E/LyricDirectionJson.cs $E/LyricDirectionSchema.cs $E/LyricMotion.cs $E/LyricDirectionPlanner.cs $E/LyricDirectionPrompt.cs $E/LyricPerformance.cs $E/LyricPerformanceExportPlan.cs $E/LyricClipChannels.cs $E/LyricExportMetrics.cs
LANG=C.UTF-8 MONO_IOMAP=all mono /tmp/direction_tests.exe
