namespace LyricParticleLive
{
    // Creative Direction Guide V1: the excerpt inserted into the AI Director prompt (LyricShowPrompt).
    // The full guide lives in Documentation~/CreativeDirectionGuide_V1_JA.md; the text between its PROMPT-BEGIN / PROMPT-END markers must equal PromptText
    // (checked by CreativeGuideTests). Edit both together. It is a recommendation, never a fixed pattern, and adds no show/1 field.
    public static class LyricCreativeGuide
    {
        public const string Title = "演出設計の指針（Creative Direction Guide V1）";

        public const string PromptText =
"- 以下は創作上の推奨であり、固定パターンではありません。歌詞の意味と世界観を最優先し、曲ごと・箇所ごとに判断してください。全行を同じ設計にしないでください。\n" +
"- 配置: 英語と日本語は意味の対応するペアとして、通常は上下2行のまとまりで配置します。長いサビや見せ場では、日英を大胆に分離してもかまいません。観客の視線誘導とアバターの見えやすさを優先し、上側・中央を基本に、下側は意図がある場合に使います。固定的な左右交互配置は避けてください。\n" +
"- 斜め配置: 左右で斜めに置くときは、原則として逆方向に10〜20度ほど傾けます。Unity上の正負ではなく、観客から見た傾き方で考えてください。左下×右上、右下×左上などは特別な構図として使えます。\n" +
"- タイポグラフィ: 英語と日本語は表示幅が違います。ペア全体の中心・端揃え・余白を意識してください。行全体・単語・重要な文字の強調を区別し、必要なら1文字ずつ拡大します。縦書きは効果的な箇所で使います。\n" +
"- フォント: show/1 にはフォントを指定する項目がありません。希望があれば notes に「未対応」として書き、項目を発明しないでください。\n" +
"- 動き: 登場・読ませる時間・退場を意識します。長い歌詞ほど全文が早めに完成するようにし、stagger で読める時間が失われないよう注意してください。大きな見せ場では、むしろ文字を安定させます。前後の歌詞の位置関係と視線の移動を考えてください。「Hold（止める）」機能はありません。存在すると仮定しないでください。\n" +
"- 粒子と発光: 粒子は歌詞の集合・出現・飛散・消失と意味で結び付けます。粒子の視認性と負荷を両立し、発光・文字サイズ・動き・粒子量を同時に最大化しないでください。HDRの白飛び、過剰な点滅、VRでの視界の遮断を避けます。Magic Circle は標準デモでは原則使わず、Ripple も必要な演出でだけ使います。\n" +
"- 全体のバランス: 主役・補助・背景の役割を考えます。通常とサビで差を付け、同じサビの繰り返しでも構図や感情に変化を付けてください。\n" +
"- 事実の扱い: 根拠のない BPM・音源の解析結果・MV の内容を、事実として書かないでください。\n";
    }
}
