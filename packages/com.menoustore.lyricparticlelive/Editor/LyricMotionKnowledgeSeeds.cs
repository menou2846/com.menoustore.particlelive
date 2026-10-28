namespace LyricParticleLive
{
    // Editorial starter ideas only. No model has verified these frames in this project.
    // Never auto-label them as user_checked. Missing source URLs are deliberately blank.
    public static class LyricMotionKnowledgeSeeds
    {
        public static MotionKnowledgeDocument Create()
        {
            var d = new MotionKnowledgeDocument();
            d.references.Add(new MotionReference { id="ref-daoko", work="Allure of the Dark", creator="Daoko", status="external_ai", provenance="別チャットで共有されたAI解析候補。映像・時刻は未照合。", note="Cyber/Glitchの雰囲気を参考にする候補。" });
            d.references.Add(new MotionReference { id="ref-aimer", work="StarRingChild（カバーMV）", creator="Aimer（楽曲）／カバー元映像の詳細未確認", status="external_ai", provenance="別チャットのAI解析候補。原動画とフレーム未照合。", note="幻想・星屑・情緒系の参考候補。" });
            d.references.Add(new MotionReference { id="ref-mili", work="world.execute(me);", creator="Mili", status="external_ai", provenance="別チャットのAI解析候補。実映像と時刻未照合。", note="数理/コード系の演出候補。" });
            d.references.Add(new MotionReference { id="ref-hinako", work="忘れじの言の葉（カバーMV）", creator="妃那子（HINAKO）", url="https://www.youtube.com/watch?v=AA0KoNnG0E4", status="external_ai", provenance="ユーザー提供のYouTubeリンクとAI解析候補。約01:13–01:23の細部は未検証。", note="神話的な文字集合・風化・微粒子。" });
            d.references.Add(new MotionReference { id="ref-minimal", work="ミニマル文字PV（出典未特定）", status="candidate", provenance="元映像タイトル・URL未確認。", note="Monotone Line Tracer / Glow Drift 等の候補だけ登録。" });
            d.references.Add(new MotionReference { id="ref-kanji", work="巨大漢字・円弧・ガラス片演出（出典未特定）", status="external_ai", provenance="約02:33–02:46というAI解析候補のみ。元映像は未照合。", note="曲名・作者・URL未特定。表示内容の引用は避ける。" });
            d.references.Add(new MotionReference { id="ref-astrolabe", work="天体観測儀・波紋文字演出（出典未特定）", status="external_ai", provenance="約01:00–01:10、02:08–02:20というAI解析候補。元映像未照合。", note="天体観測儀、円形文字、Ripple、霧、括弧の強調。" });

            d.observations.Add(new MotionObservation { id="obs-daoko-glitch", referenceId="ref-daoko", visible="サイバーなノイズ・グリッチ風の文字の乱れという解析候補。", inference="区間ごとの小さな歪み・色ズレ・速度変化を組み合わせる案。", status="external_ai", note="元映像未視聴。実際にこの動作があるとは断定しない。" });
            d.observations.Add(new MotionObservation { id="obs-aimer-stars", referenceId="ref-aimer", visible="文字が微細な光として浮遊し消えるという解析候補。", inference="文字集合・フェード・星屑・残像の組合せ。", status="external_ai", note="フレームと時間帯の検証なし。" });
            d.observations.Add(new MotionObservation { id="obs-mili-code", referenceId="ref-mili", visible="数式/コード/タイプライター/警告表示風の文字演出という解析候補。", inference="既存の文字ごとのstagger・レイヤーと位置移動で一部近似。", status="external_ai" });
            d.observations.Add(new MotionObservation { id="obs-hinako-dust", referenceId="ref-hinako", start="01:13", end="01:23", visible="文字が微粒子から形成され、風化・散乱して消えるような演出という提供解析。", inference="assemble3D、scatter、fadeOut、Particle Fusionを組み合わせる。", status="external_ai", note="0.6秒・1.2m/s等の数値は解析候補であり採用値ではない。" });
            d.observations.Add(new MotionObservation { id="obs-minimal-lines", referenceId="ref-minimal", visible="モノクロ文字と微細な光・線・破片を組み合わせるという未確認候補。", inference="アウトラインと少量の粒子で静かな表現を目指す。", status="candidate" });
            d.observations.Add(new MotionObservation { id="obs-kanji-impact", referenceId="ref-kanji", start="02:33", end="02:46", visible="巨大漢字の入替、円弧線、ガラス片風の飛散という提供解析。", inference="巨大背景文字＋単発の強調／scatter。円弧や破片は将来のSpatial FX候補。", status="external_ai" });
            d.observations.Add(new MotionObservation { id="obs-astrolabe-orbit", referenceId="ref-astrolabe", start="01:00", end="01:10", visible="円形文字と天体観測儀風オーナメント、水面Rippleという提供解析。", inference="円弧レイアウトとSpatial FX rippleを別レイヤーで扱う。", status="external_ai", note="半径1.5–2.5m等は未検証の仮値。" });
            d.observations.Add(new MotionObservation { id="obs-astrolabe-core", referenceId="ref-astrolabe", start="02:08", end="02:20", visible="霧の中で特定の語句や括弧を強調するという提供解析。", inference="文言を変更せず、重要文字のGlow/Scaleのみ強調。", status="external_ai" });

            // Capability is not an observation. These are authoring contract candidates,
            // separate from references and recipes so future Unity verification can update them.
            d.capabilities.Add(new MotionCapability { id="cap-direction", feature="歌詞の登場/退場・移動", status="supported", mapping="direction/1: entrance, exit, scatter, drift, stagger, helixなど", limits="複雑な任意曲線の時刻キーフレーム指定は未実装。" });
            d.capabilities.Add(new MotionCapability { id="cap-typography", feature="行・文字のレイアウト", status="supported", mapping="show/1 typography: preset/position/scale/rotation/emphasis", limits="任意の円環上へ一文字ずつ自動配列する専用編集は未実装。" });
            d.capabilities.Add(new MotionCapability { id="cap-visual", feature="文字発光・Glow・Dissolve", status="supported", mapping="show/1 visual: core/halo/glow/sparkle/dissolve/flash", limits="HDR/Bloomの最終見た目はUnityで検証が必要。" });
            d.capabilities.Add(new MotionCapability { id="cap-particle", feature="Particle Fusion基本演出", status="supported", mapping="show/1 particles: layers / inkDensity / accents", limits="最大粒子数・VRChat負荷・OS/Shader環境を確認する。" });
            d.capabilities.Add(new MotionCapability { id="cap-inkmesh", feature="InkMesh文字形状粒子", status="partial", mapping="show/1 particles: inkPerGlyph / inkPoints / colorModeなど", limits="PR #12系、Unity Editor/VRChat実機は未検証。形状対応と負荷に注意。" });
            d.capabilities.Add(new MotionCapability { id="cap-spatial-ripple", feature="波紋・魔法陣等のSpatial FX", status="supported", mapping="show/1 spatialFx: ripple / magicCircle", limits="見た目・VR負荷は実機で確認する。" });
            d.capabilities.Add(new MotionCapability { id="cap-connection-lines", feature="星座・接続ライン", status="future", mapping="show/1に星間接続ラインの専用項目なし", limits="現在は配置のみ近似可能。" });
            d.capabilities.Add(new MotionCapability { id="cap-glass-fragments", feature="ガラス破片メッシュ", status="future", mapping="show/1に独立ガラスFragment Meshの専用項目なし", limits="文字scatterで印象のみ近似。" });
            d.capabilities.Add(new MotionCapability { id="cap-system-windows", feature="システム警告/UIウィンドウ", status="future", mapping="show/1にWindow Overlayの専用項目なし", limits="文字のstaggerと配置のみ近似。" });

            Add(d, "recipe-glitch-signal", "Glitch Signal Cascade", "Cyber / Glitch", "不穏・電子音・デジタル崩壊のアクセント", "短いjitter/glitch/warpとscatterを局所的に使う。", "重要な語句だけに適用し、読書時間を確保。", "粒子は出現・退場の短いBurstのみ。", "打点付近の単発イベント、常時点滅は避ける。", "partial", "0.1秒周期等の激しいストロボ禁止。", "obs-daoko-glitch");
            Add(d, "recipe-stellar-float", "Stellar Floating Dissolve", "Stellar / Emotional", "浮遊する光の言葉", "ゆっくり浮き、薄く分散して退場する。", "透明感のある余白の多いレイアウト。", "文字色に寄せた少量の星屑。", "歌詞を読ませたあとにゆっくり消す。", "partial", "白飛びと過密な粒子を避ける。", "obs-aimer-stars");
            Add(d, "recipe-aether-breath", "Aether Breath Pulse", "Stellar / Emotional", "呼吸するような柔らかい強調", "短い拡大と静止を組み合わせる。", "主役文字は大きく、翻訳は読める位置を維持。", "Glowを局所的に増やす。", "強い連続点滅ではなく緩い単発Pulse。", "supported", "VRの視認性を優先。", "obs-aimer-stars");
            Add(d, "recipe-constellation", "Constellation Line Connect", "Stellar / Emotional", "星座のように言葉を結ぶ", "別々の文字を配置し、つながるように見せる。", "文字群に奥行き差を作る。", "線による連結は現行show/1では未実装。", "接続はゆっくり。", "future", "細い線でも視界を遮らない。", "obs-aimer-stars");
            Add(d, "recipe-smoke-drift", "Ethereal Smoke Drift", "Stellar / Emotional", "霧に浮かぶ歌詞", "ゆったり移動、ゆっくりfadeOut。", "余白を増やして行間を広げる。", "mist/Dissolve系の既存表現で近似。", "画面の明滅は抑える。", "partial", "文字を低コントラストにし過ぎない。", "obs-aimer-stars");
            Add(d, "recipe-minimal-dust", "Minimal Dust Stroke", "Minimal / Elegant", "静かな線・点描", "最小限のstaggerとfade。", "細い輪郭・モノトーン・短い歌詞塊。", "稀なSparkle/Dust。", "登場と退場の瞬間だけアクセント。", "partial", "背景と文字のコントラストを保つ。", "obs-minimal-lines");
            Add(d, "recipe-parametric-typography", "Parametric Path Typography", "Mathematical / Digital", "数式的な軌道で文字を並べる", "既存helix/pathと移動を限定活用。", "座標・文字間隔を規則的に変える。", "必要な場所のみ微細なアクセント。", "手入力の時間値は推測と分ける。", "partial", "巨大な軌道で観客を囲み過ぎない。", "obs-mili-code");
            Add(d, "recipe-system-window", "System Window Typography", "Mathematical / Digital", "コード・システム警告風の語り口", "タイプライター状のstaggerを利用。", "UIウィンドウ散乱自体は今後の拡張。", "基本は無し、警告時に少量。", "重要語だけ逐次出現。", "future", "警告的な激しい点滅を避ける。", "obs-mili-code");
            Add(d, "recipe-kanji-monolith", "Kanji Monolith Sequence", "Kanji / Impact", "打点ごとに巨大キーワードを切り替える", "大きな文字が左右/奥行から入替。", "大きな文字の出現中でもアバターを隠さない。", "単発Scatter/Dust。", "歌詞の意味に沿う箇所だけ。", "partial", "視界全面の巨大文字を常時重ねない。", "obs-kanji-impact");
            Add(d, "recipe-glass-fragment", "Glass Fragment Reveal", "Kanji / Impact", "ガラス片風の文字の分解", "断片が収束・飛散するような動き。", "まず文字のscatterで近似。", "独立のガラス破片Rendererは未実装。", "瞬間的なアクセント。", "future", "鋭い高輝度の点滅を抑える。", "obs-kanji-impact");
            Add(d, "recipe-impact-pulse", "Impact Pulse", "Kanji / Impact", "衝撃的な単発強調", "一度だけ拡大または揺れ、速やかに落ち着く。", "重要な1文字または1語に限定。", "必要なら短い発光・burst。", "短時間の一撃、周期ストロボは行わない。", "supported", "0.1秒周期の連続フラッシュ禁止。", "obs-kanji-impact");
            Add(d, "recipe-runes-dust", "Runes & Dust Dissolve", "Mythic / Dust", "古代の文字が粒子から生まれ風化する", "assemble3D/scatter/fadeOutを部分的に使う。", "書体と余白で神話的な雰囲気を作る。", "InkMeshまたはParticle Fusionを出現/退場だけ強調。", "出現・読書・風化の三段階。", "partial", "点数とHDR量を制限しVR負荷を抑える。", "obs-hinako-dust");
            Add(d, "recipe-ancient-scroll", "Ancient Scroll Layer", "Mythic / Dust", "巻物のような文字の重なり", "奥行きのある文字レイヤーを少しずつ移動。", "遠景の装飾文字を主役より弱く表示。", "軽いDustのみ。", "長い歌詞では読める時間を確保。", "partial", "背景の文字を増やし過ぎない。", "obs-hinako-dust");
            Add(d, "recipe-astrolabe-ripple", "Astrolabe & Ripple Typography", "Celestial / Geometric", "円環と波紋の幻想的な演出", "円形/らせん状の字配置を部分的に近似。", "円環文字は既存pathで近似、装飾機械は別実装候補。", "Spatial FX rippleを必要なときだけ併用。", "回転はゆっくり、歌詞を読めるように。", "partial", "VRの酔いと眩しさを抑制。", "obs-astrolabe-orbit");
            Add(d, "recipe-bracket-core", "Bracketed Core Focus", "Celestial / Geometric", "括弧や引用符で囲まれた重要語を強調", "文字そのものは変えず、opacityやglowで強調。", "元歌詞の文字・括弧・記号を変更しない。", "控えめな発光アクセント。", "重要語の部分だけ。", "supported", "読みやすさ優先、周囲の文字も消し過ぎない。", "obs-astrolabe-core");
            return d;
        }

        static string CapabilityFor(string id)
        {
            switch (id)
            {
                case "recipe-constellation": return "cap-connection-lines,cap-typography";
                case "recipe-glass-fragment": return "cap-glass-fragments,cap-direction";
                case "recipe-system-window": return "cap-system-windows,cap-direction";
                case "recipe-runes-dust": return "cap-direction,cap-inkmesh,cap-visual";
                case "recipe-astrolabe-ripple": return "cap-typography,cap-spatial-ripple";
                case "recipe-stellar-float": return "cap-direction,cap-particle,cap-visual";
                case "recipe-minimal-dust": return "cap-visual,cap-particle";
                case "recipe-glitch-signal": return "cap-direction,cap-visual";
                case "recipe-ancient-scroll": return "cap-typography,cap-visual";
                case "recipe-bracket-core": return "cap-typography,cap-visual";
                case "recipe-parametric-typography": return "cap-direction,cap-typography";
                case "recipe-smoke-drift": return "cap-direction,cap-visual";
                case "recipe-aether-breath": return "cap-direction,cap-visual";
                case "recipe-impact-pulse": return "cap-visual,cap-direction";
                default: return "cap-direction";
            }
        }

        static void Add(MotionKnowledgeDocument d, string id, string title, string family,
            string intention, string motion, string typography, string particles, string timing,
            string capability, string safety, string observations)
        {
            d.recipes.Add(new MotionRecipe {
                id = id, title = title, family = family, intention = intention, motion = motion,
                typography = typography, particles = particles, timing = timing, capability = capability,
                safety = safety, observationIds = observations,
                capabilityIds = CapabilityFor(id), status = "external_ai"
            });
        }
    }
}
