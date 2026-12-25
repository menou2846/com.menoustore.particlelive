using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director 3.0 Phase 1, window side: line locks and "re-propose only these lines".
    // The window only keeps the lists and draws; every rule (what is refused, what must stay identical) is in LyricShowGuard and is applied
    // inside LyricShowCompose.Plan through Targets().Guard. Locks live in the AI Director draft (this PC / this project, per LyricPerformance):
    // no Song / Performance / Scene data is written for a lock.
    public sealed partial class LyricShowWindow
    {
        [SerializeField] List<LyricLineLock> locks = new List<LyricLineLock>();
        [SerializeField] List<LyricLineLock> scopeLines = new List<LyricLineLock>();   // the lines of the limited re-proposal
        [SerializeField] bool scopeOn, scopeDirection = true, scopeTypography = true, scopeVisual = true;
        [SerializeField] string scopeInstruction = "", concept = "";
        readonly HashSet<long> marked = new HashSet<long>();                          // checked rows of the line list (not saved)

        bool ScopeActive { get { return scopeOn && scopeLines.Count > 0; } }

        ShowGuard BuildGuard()
        {
            if (!performance || locks.Count == 0 && !ScopeActive) return null;
            var g = LyricShowGuard.Build(performance, locks, ScopeActive ? scopeLines : null);
            g.Direction = scopeDirection; g.Typography = scopeTypography; g.Visual = scopeVisual;
            g.Instruction = scopeInstruction ?? ""; g.Concept = concept ?? "";
            return g;
        }

        HashSet<long> LockedKeys() { return performance && locks.Count > 0 ? LyricShowGuard.Build(performance, locks, null).Locked : new HashSet<long>(); }
        bool IsLineLocked(int track, int line) { return locks.Count > 0 && LockedKeys().Contains(ShowGuard.Key(track, line)); }

        bool ValidKey(long key)
        {
            int ti = ShowGuard.TrackOf(key), li = ShowGuard.LineOf(key);
            return performance && ti >= 0 && ti < performance.tracks.Count && performance.tracks[ti] != null && performance.tracks[ti].song && li < performance.tracks[ti].song.lines.Count;
        }

        LyricLineLock NewLock(long key)
        {
            int ti = ShowGuard.TrackOf(key), li = ShowGuard.LineOf(key);
            var l = performance.tracks[ti].song.lines[li];
            return new LyricLineLock { track = ti, line = li, text = l.text ?? "", start = l.start };
        }

        // Locks / scope are inputs of the plan: the validation becomes stale (digest) and the generated prompt is marked as old.
        void GuardChanged(string message)
        {
            promptResult = null;
            CheckStale();
            SaveDraft();
            if (message != null) Say(message, MessageType.Info);
            RepaintBoth();
        }

        void SetLocked(IEnumerable<long> keys, bool on)
        {
            var locked = LockedKeys(); int n = 0;
            foreach (long k in keys.Where(ValidKey).ToList())
            {
                if (on && !locked.Contains(k)) { locks.Add(NewLock(k)); n++; }
                else if (!on) n += locks.RemoveAll(x => x.track == ShowGuard.TrackOf(k) && x.line == ShowGuard.LineOf(k));
            }
            GuardChanged(n == 0 ? (on ? "チェックした行はすでにロックされています。" : "チェックした行にロックはありません。")
                : on ? n + " 行をロックしました。AIの回答と手動調整から保護されます（ロックはこのPCのAI Director下書きに保存されます）。" : n + " 行のロックを解除しました。");
        }

        void ScopeFromMarked()
        {
            scopeLines = marked.Where(ValidKey).OrderBy(k => k).Select(NewLock).ToList();
            scopeOn = scopeLines.Count > 0;
            GuardChanged(scopeLines.Count + " 行をAI再提案の対象にしました。「AI提案」タブで指示を書き、プロンプトを生成してください。");
        }

        // Line list (手動仕上げ): actions for the checked rows.
        void DrawLockBar(HashSet<long> locked)
        {
            marked.RemoveWhere(k => !ValidKey(k));
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(marked.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("ロック", "チェックした行をロックします。ロックした行は、AIの回答と手動調整で変更されません。"), GUILayout.Height(20))) SetLocked(marked, true);
                if (GUILayout.Button(new GUIContent("解除", "チェックした行のロックを解除します。"), GUILayout.Height(20))) SetLocked(marked, false);
                if (GUILayout.Button(new GUIContent("AI再提案の対象に", "チェックした行だけをAIに作り直してもらいます（「AI提案」タブで指示を書きます）。"), GUILayout.Height(20))) ScopeFromMarked();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("表示中を全てチェック", "検索で絞り込んだ行をまとめてチェックします。"), GUILayout.Height(18))) foreach (var row in listRows) marked.Add(ShowGuard.Key(row.Track, row.Line));
            using (new EditorGUI.DisabledScope(marked.Count == 0))
                if (GUILayout.Button("チェックを外す", GUILayout.Height(18))) marked.Clear();
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("チェック " + marked.Count + " 行　ロック中 " + locked.Count + " 行" + (ScopeActive ? "　再提案の対象 " + scopeLines.Count + " 行" : ""), Ui.Muted);
            DrawBrokenLocks();
        }

        void DrawBrokenLocks()
        {
            if (!performance || locks.Count == 0) return;
            var broken = LyricShowGuard.Reconcile(performance, locks);
            if (broken.Count == 0) return;
            EditorGUILayout.HelpBox("照合できないロックが " + broken.Count + " 件あります。解決するまでAIの回答は検証・適用できません。\n" + string.Join("\n", broken.Take(4).ToArray()), MessageType.Error);
            if (GUILayout.Button("照合できないロックを解除する"))
            {
                var ok = LockedKeys();
                int n = locks.RemoveAll(k => !ok.Contains(ShowGuard.Key(k.track, k.line)) || !ValidKey(ShowGuard.Key(k.track, k.line)) || performance.tracks[k.track].song.lines[k.line].text != k.text);
                GuardChanged(n + " 件のロックを解除しました。必要な行は一覧でロックし直してください。");
            }
        }

        string LockLabel(LyricLineLock k) { return LyricShowGuard.Label(performance, k.track, k.line); }

        // AI提案: what the next prompt / answer may change.
        void DrawScopeCard()
        {
            BeginCard("変更の範囲（行ロック・選択した行だけの再提案）", "ロックした行はAIの回答で変更されません。行のチェック・ロックは「手動仕上げ」の行一覧で行います。");
            if (!performance) { GUILayout.Label("「素材」タブでLyricPerformanceを選択してください。", Ui.Note); EndCard(); return; }
            var locked = LockedKeys();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(locked.Count == 0 ? "ロック中の行はありません。" : "ロック中 " + locked.Count + " 行（変更禁止）: " + string.Join("、", locks.Take(4).Select(LockLabel).ToArray()) + (locks.Count > 4 ? " ほか" : ""), EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("行一覧を開く", GUILayout.Width(100))) { activeStep = PageFinish; GUI.FocusControl(null); }
            EditorGUILayout.EndHorizontal();
            DrawBrokenLocks();

            EditorGUI.BeginChangeCheck();
            using (new EditorGUI.DisabledScope(scopeLines.Count == 0))
                scopeOn = EditorGUILayout.ToggleLeft("選択した行だけを再提案する（対象 " + scopeLines.Count + " 行。OFFのときは曲全体が対象です）", scopeOn && scopeLines.Count > 0);
            if (scopeLines.Count == 0)
                GUILayout.Label("対象行は未選択です。「手動仕上げ」の行一覧で行にチェックを入れ、「AI再提案の対象に」を押してください。", Ui.Note);
            else
            {
                GUILayout.Label("対象: " + string.Join("、", scopeLines.Take(6).Select(k => LockLabel(k) + (locked.Contains(ShowGuard.Key(k.track, k.line)) ? "（ロック中のため変更されません）" : "")).ToArray()) + (scopeLines.Count > 6 ? " ほか" + (scopeLines.Count - 6) + "行" : ""), EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("対象行をクリア（曲全体に戻す）", GUILayout.Width(220))) { scopeLines.Clear(); scopeOn = false; GUI.changed = true; }
            }
            if (ScopeActive)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label("変更する項目", GUILayout.Width(84));
                scopeDirection = EditorGUILayout.ToggleLeft("動き", scopeDirection, GUILayout.Width(70));
                scopeTypography = EditorGUILayout.ToggleLeft("配置", scopeTypography, GUILayout.Width(70));
                scopeVisual = EditorGUILayout.ToggleLeft("見た目・発光", scopeVisual, GUILayout.Width(120));
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                GUILayout.Label("この範囲への指示（例: もっと大胆な登場に ／ 発光だけ弱く ／ 文字演出を統一して）", Ui.Muted);
                scopeInstruction = EditorGUILayout.TextArea(scopeInstruction ?? "", GUILayout.MinHeight(38));
                GUILayout.Label("曲全体の演出コンセプト（AIへの参考情報。曲全体を適用したときのAIの説明が入ります。編集できます）", Ui.Muted);
                concept = EditorGUILayout.TextArea(concept ?? "", GUILayout.MinHeight(38));
                EditorGUILayout.HelpBox("対象行以外への指定、共通設定（direction.common・typography.stage・粒子レイヤー・Spatial FX・mood）は、回答に書かれていても検証時に拒否され、適用されません。", MessageType.Info);
            }
            if (EditorGUI.EndChangeCheck()) GuardChanged(null);
            EndCard();
        }

        // ③ 検証結果: what the guard refused in this answer.
        void DrawGuardResult()
        {
            if (plan == null || !plan.Guarded) return;
            string head = "保護: ロック中 " + LockedKeys().Count + " 行" + (ScopeActive ? " ／ 再提案の対象 " + scopeLines.Count + " 行のみ変更可" : "") + "。";
            if (plan.Rejected.Count == 0) { EditorGUILayout.HelpBox(head + "この回答に、拒否した指定はありません。", MessageType.Info); return; }
            EditorGUILayout.HelpBox(head + "拒否した指定 " + plan.Rejected.Count + " 件（適用されません。全件は「詳細」の「警告・未反映」）:\n"
                + string.Join("\n", plan.Rejected.Take(6).Select(x => "・" + x.What.Replace("拒否: ", "") + " — " + x.Why).ToArray()) + (plan.Rejected.Count > 6 ? "\n…ほか " + (plan.Rejected.Count - 6) + " 件" : ""), MessageType.Warning);
        }
    }
}
