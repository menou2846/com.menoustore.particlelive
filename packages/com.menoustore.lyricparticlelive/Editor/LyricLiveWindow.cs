using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    public class LyricLiveWindow : EditorWindow
    {
        [SerializeField] LyricSong song;
        [SerializeField] string lyrics="ここから始まる\n光の向こうへ\n言葉が空にほどける";
        [SerializeField] bool exportFbx;
        [SerializeField] int tab,selectedLine,selectedCharacter,editLevel;
        [SerializeField] float seekStep=.1f;
        [SerializeField] bool shiftFollowing=true;
        Vector2 scroll,lineScroll;
        LyricRig visual;
        float time;
        double playOrigin,changedAt;
        bool playing,snap=true,autoPreview=true,previewDirty,spatialOpen,effectsOpen;
        int tapIndex,linePreset;
        string message;
        string[] installedFonts;
        [SerializeField] bool favoritesOnly;
        readonly Dictionary<string,string> fontSearches=new Dictionary<string,string>();
        readonly Dictionary<string,Vector2> fontScrolls=new Dictionary<string,Vector2>();
        readonly LyricWaveformPanel wavePanel=new LyricWaveformPanel();
        [NonSerialized] UnityEditor.PackageManager.Requests.AddRequest packageRequest;
        public LyricSong Song=>song;
        public LyricRig Rig=>visual;
        public float PreviewTime=>time;
        public int PreviewLine=>selectedLine;
        public bool IsPlaying=>playing;
        public float SeekStep=>seekStep;
        public void Seek(float value){Stop();time=Mathf.Clamp(value,0,song?song.Duration:0);Repaint();}
        public void TogglePlayback(){if(playing)Stop();else Play();}
        public void RecordTime(){Tap();}
        public void RefreshPreview(){Safe(Rebuild);}
        public void SetThickness(float value){if(!song)return;Undo.RecordObject(song,"FBX thickness");song.fbxThickness=Mathf.Max(0,value);EditorUtility.SetDirty(song);Repaint();}
        
        public static void OpenSong(LyricSong value){var w=GetWindow<LyricLiveWindow>("Lyric 設定");w.Stop();w.ClearPreview();w.song=value;w.time=0;w.selectedLine=0;w.tapIndex=0;w.MarkChanged();w.Show();}
        [MenuItem("Meno Tools/Lyric Particle Live/歌詞エディター",false,100)]
        public static void Open(){GetWindow<LyricLiveWindow>("Lyric 設定").minSize=new Vector2(620,380);}
        void OnEnable(){packageRequest=null;minSize=new Vector2(620,380);EditorApplication.update+=Tick;Undo.undoRedoPerformed+=OnUndo;}
        void OnDisable(){EditorApplication.update-=Tick;Undo.undoRedoPerformed-=OnUndo;Stop();AudioPreview.Release();ClearPreview();}
        void OnUndo(){ClearPreview();MarkChanged();}
        void ClearPreview(){visual?.Dispose();visual=null;}
        void MarkChanged(){if(song)EditorUtility.SetDirty(song);previewDirty=true;changedAt=EditorApplication.timeSinceStartup;Repaint();}
        // Use the editor clock for both the glyphs and cursor; AudioUtil position may remain stale.
        float PlaybackTime(){if(AudioPreview.IsLoading)return time;return Mathf.Clamp((float)(EditorApplication.timeSinceStartup-playOrigin),0,song.Duration);}
        void Tick()
        {
            // Playback must not depend on package-manager maintenance succeeding.
            if(playing&&AudioPreview.IsLoading)playOrigin=EditorApplication.timeSinceStartup-time;
            if(playing&&!string.IsNullOrEmpty(AudioPreview.Error)){Stop();message=AudioPreview.Error;}
            if(playing&&song){time=PlaybackTime();if(time>=song.Duration)Stop();Repaint();}
            if(packageRequest!=null)
            {
                try
                {
                    if(packageRequest.IsCompleted)
                    {
                        var finished=packageRequest;packageRequest=null;
                        message=PackageResultMessage(finished.Status,finished.Error?.message);Repaint();
                    }
                }
                catch(Exception ex){packageRequest=null;message="導入状態を取得できません。Package Managerで確認してください："+ex.GetBaseException().Message;Repaint();}
            }
            if(autoPreview&&previewDirty&&song&&song.lines.Count>0&&EditorApplication.timeSinceStartup-changedAt>.5&&!EditorGUIUtility.editingTextField){previewDirty=false;Safe(Rebuild);}
        }
        internal static string PackageResultMessage(UnityEditor.PackageManager.StatusCode status,string detail)
        {
            return status==UnityEditor.PackageManager.StatusCode.Success?"FBX Exporterを導入しました。":string.IsNullOrEmpty(detail)?"導入結果を取得できません。Package Managerで状態を確認してください。":detail;
        }
        void Stop(){if(playing&&song)time=PlaybackTime();playing=false;AudioPreview.Stop();}
        void Play()
        {
            if(!song)return;
            if(visual==null && song.lines.Count>0)Safe(Rebuild);
            Safe(()=>{if(time>=song.Duration)time=0;if(song.music&&time<song.music.length)AudioPreview.Play(song.music,time);playOrigin=EditorApplication.timeSinceStartup-time;playing=true;});
        }
        void Rebuild(){var rebuilt=LyricTimelineBuilder.Build(song);ClearPreview();visual=rebuilt;previewDirty=false;message="更新済み："+visual.glyphs.Count+"文字 / "+visual.glyphs.Sum(g=>g.mesh.vertexCount).ToString("N0")+"頂点";Repaint();}
        void Safe(Action action){try{action();}catch(Exception ex){message=ex.GetBaseException().Message;Debug.LogException(ex.GetBaseException());Repaint();}}
        void NewSong()
        {
            string path=EditorUtility.SaveFilePanelInProject("歌詞プロジェクトを保存","MyLyrics","asset","");if(path.Length==0)return;
            Stop();ClearPreview();song=CreateInstance<LyricSong>();song.useWindowsFont=true;AssetDatabase.CreateAsset(song,path);AssetDatabase.SaveAssets();time=0;tapIndex=0;
        }
        void OnGUI()
        {
            GUILayout.Label("LYRIC PARTICLE LIVE  1.0.1",EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            var next=(LyricSong)EditorGUILayout.ObjectField(song,typeof(LyricSong),false);
            if(next!=song){Stop();ClearPreview();song=next;time=0;tapIndex=0;MarkChanged();}
            if(GUILayout.Button("新規",GUILayout.Width(45)))NewSong();
            if(GUILayout.Button("保存",GUILayout.Width(45)))AssetDatabase.SaveAssets();
            if(GUILayout.Button("プレビュー",GUILayout.Width(90)))LyricPreviewWindow.OpenFor(this);
            EditorGUILayout.EndHorizontal();
            int nextTab=GUILayout.Toolbar(tab,new[]{"① 音源・歌詞","② 時刻・行・文字","共通設定","生成"});
            if(nextTab!=tab){tab=nextTab;scroll=Vector2.zero;GUI.FocusControl(null);}
            if(!song){EditorGUILayout.HelpBox("新規で歌詞プロジェクトを作るか、既存のプロジェクトを開いてください。",MessageType.Info);return;}
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.None);
            scroll=EditorGUILayout.BeginScrollView(scroll);
            Undo.RecordObject(song,"Edit lyric settings");EditorGUI.BeginChangeCheck();
            if(tab==0)DrawInput();else if(tab==1)DrawTiming();else if(tab==2)DrawCommon();else DrawExport();
            if(EditorGUI.EndChangeCheck())MarkChanged();
            EditorGUILayout.EndScrollView();HandleShortcuts();
        }
        void DrawInput()
        {
            GUILayout.Label("音源と歌詞",EditorStyles.boldLabel);
            using(new EditorGUI.DisabledScope(song.lines.Count==0))if(GUILayout.Button("タイミング・演出を残して歌詞を差し替え（別版）"))LyricReplaceWindow.Open(song);
            var clip=(AudioClip)EditorGUILayout.ObjectField("音源",song.music,typeof(AudioClip),false);if(clip!=song.music){Stop();song.music=clip;}
            song.bpm=Mathf.Max(1,EditorGUILayout.FloatField("BPM",song.bpm));
            song.beatOffset=Mathf.Max(0,EditorGUILayout.FloatField("最初の拍（秒）",song.beatOffset));
            song.beatsPerLine=Mathf.Max(.25f,EditorGUILayout.FloatField("仮配置：1行の拍数",song.beatsPerLine));
            lyrics=EditorGUILayout.TextArea(lyrics,GUILayout.MinHeight(170));
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("入力から行を作成")){song.lines=LyricSong.Parse(lyrics,song.bpm,song.beatOffset,song.beatsPerLine);tapIndex=0;selectedLine=0;MarkChanged();message="行一覧を作成しました。②でタイミングを調整できます。";}
            if(GUILayout.Button("TXT / LRC 読み込み")){string path=EditorUtility.OpenFilePanel("歌詞を選択","","txt,lrc");if(path.Length>0)Safe(()=>lyrics=File.ReadAllText(path));}
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.HelpBox("行を作成すると、現在の行・文字設定を置き換えます。部分修正は②の行一覧を直接編集してください。フォントの共通値は『共通設定』、行別フォントは②にあります。",MessageType.Info);
        }
        public void DrawTransport(bool showRecord=false)
        {
            if(!song)return;
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button(playing?"■ 一時停止":"▶ 試聴",GUILayout.Width(90)))TogglePlayback();
            if(GUILayout.Button("先頭",GUILayout.Width(45)))Seek(0);
            GUILayout.Label("移動幅",GUILayout.Width(48));
            seekStep=EditorGUILayout.IntPopup(Mathf.RoundToInt(seekStep*1000),new[]{"10ms","50ms","100ms","250ms","500ms","1秒"},new[]{10,50,100,250,500,1000})/1000f;
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("←",GUILayout.Width(35)))Seek(time-seekStep);
            if(GUILayout.Button("→",GUILayout.Width(35)))Seek(time+seekStep);
            EditorGUI.BeginChangeCheck();float value=GUILayout.HorizontalSlider(time,0,song.Duration);if(EditorGUI.EndChangeCheck())Seek(value);
            EditorGUI.BeginChangeCheck();value=EditorGUILayout.DelayedFloatField(time,GUILayout.Width(78));if(EditorGUI.EndChangeCheck())Seek(value);
            GUILayout.Label("秒",GUILayout.Width(20));EditorGUILayout.EndHorizontal();
                        EditorGUILayout.BeginHorizontal();
            GUILayout.Label(AudioPreview.IsLoading?"準備中…":"試聴音量",GUILayout.Width(65));
            EditorGUI.BeginChangeCheck();float level=GUILayout.HorizontalSlider(AudioPreview.Volume,0,1);
            if(EditorGUI.EndChangeCheck())AudioPreview.Volume=level;
            GUILayout.Label(Mathf.RoundToInt(AudioPreview.Volume*100)+"%",GUILayout.Width(38));
            bool muted=GUILayout.Toggle(AudioPreview.Muted,"ミュート",GUILayout.Width(80));if(muted!=AudioPreview.Muted)AudioPreview.Muted=muted;
            EditorGUILayout.EndHorizontal();
            if(showRecord && GUILayout.Button("今の時刻を記録"))Tap();
        }
        public void HandleShortcuts()
        {
            if(Event.current.type!=EventType.KeyDown||EditorGUIUtility.editingTextField)return;
            var key=Event.current.keyCode;
            if(key==KeyCode.Space){TogglePlayback();Event.current.Use();}
            else if(key==KeyCode.LeftArrow||key==KeyCode.RightArrow){Seek(time+(key==KeyCode.LeftArrow?-1:1)*seekStep*(Event.current.shift?5:1));Event.current.Use();}
            else if(key==KeyCode.T){Tap();Event.current.Use();}
        }
        void DrawTiming()
        {
            bool wasChanged=GUI.changed;DrawTransport();wavePanel.Draw(this);GUI.changed=wasChanged;
            autoPreview=EditorGUILayout.Toggle("変更を自動プレビュー",autoPreview);
            if(GUILayout.Button("プレビュー更新"))RefreshPreview();
            snap=EditorGUILayout.Toggle("記録を1/4拍に揃える",snap);
            shiftFollowing=EditorGUILayout.Toggle("記録時に後続の行も移動",shiftFollowing);
            if(song.lines.Count==0){EditorGUILayout.HelpBox("①で歌詞の行を作成してください。",MessageType.Info);return;}
            tapIndex=Mathf.Clamp(EditorGUILayout.IntField("次に記録する行",tapIndex+1)-1,0,song.lines.Count);
            if(GUILayout.Button(tapIndex<song.lines.Count?"今の時刻を記録 → "+song.lines[tapIndex].text:"記録完了（行番号を戻すと再記録）",GUILayout.Height(28)))Tap();
            GUILayout.Label("開始秒 / 消滅開始秒",EditorStyles.miniLabel);
            lineScroll=EditorGUILayout.BeginScrollView(lineScroll,GUILayout.Height(Mathf.Min(180,Mathf.Max(52,song.lines.Count*24+8))));
            for(int i=0;i<song.lines.Count;i++)
            {
                var line=song.lines[i];EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button((i+1).ToString(),GUILayout.Width(30))){selectedLine=i;selectedCharacter=0;tapIndex=i;Seek(line.start);}
                line.text=EditorGUILayout.TextField(line.text);line.start=EditorGUILayout.FloatField(line.start,GUILayout.Width(65));line.end=EditorGUILayout.FloatField(line.end,GUILayout.Width(65));
                if(GUILayout.Button("×",GUILayout.Width(22))){song.lines.RemoveAt(i);MarkChanged();EditorGUILayout.EndHorizontal();break;}
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            if(song.lines.Count>0)DrawLineAndCharacter();
        }
        void Tap()
        {
            if(!song||tapIndex>=song.lines.Count)return;
            Safe(()=>
            {
                float target=playing?PlaybackTime():time;
                if(snap){float beat=60/song.bpm/4;target=Mathf.Max(0,song.beatOffset+Mathf.Round((target-song.beatOffset)/beat)*beat);}
                float delta=target-song.lines[tapIndex].start;Undo.RecordObject(song,"Record and shift lyric timing");song.RecordLineTime(tapIndex,target,shiftFollowing);
                tapIndex++;MarkChanged();message="記録しました。"+(shiftFollowing?"後続も "+delta.ToString("+0.000;-0.000;0.000")+" 秒移動しました。":"後続の時刻は変更していません。");
            });
        }
        void DrawCommon()
        {
            EditorGUILayout.HelpBox("優先順位：文字の個別設定 ＞ 行の設定 ＞ この共通設定。行・文字の設定開始時に一式をコピーします。",MessageType.Info);
            DrawFont("common",ref song.useWindowsFont,ref song.windowsFont,ref song.font);
            song.height=Mathf.Max(.001f,EditorGUILayout.FloatField("共通サイズ（mm）",song.height*1000)/1000);
            song.color=EditorGUILayout.ColorField("共通色",song.color);song.brightness=Mathf.Max(0,EditorGUILayout.FloatField("明るさ",song.brightness));
            song.entrance=EditorGUILayout.Popup("出現",song.entrance,CharacterStyle.EntranceNames);song.exit=EditorGUILayout.Popup("消滅",song.exit,CharacterStyle.ExitNames);
            song.assembleOnEnter=EditorGUILayout.Toggle("粒子の集合を出現に重ねる",song.assembleOnEnter);song.scatterWithExit=EditorGUILayout.Toggle("粒子散開を消滅の動きに重ねる",song.scatterWithExit);
            if(song.exit==9)song.exitDirection=EditorGUILayout.Vector3Field("消滅時の移動量（m）",song.exitDirection);
            song.enter=Mathf.Max(.01f,EditorGUILayout.FloatField("出現時間（秒）",song.enter));song.scatterTime=Mathf.Max(.01f,EditorGUILayout.FloatField("消滅時間（秒）",song.scatterTime));
            song.scatterDistance=Mathf.Max(0,EditorGUILayout.FloatField("散る距離（m）",song.scatterDistance));song.drift=Mathf.Max(0,EditorGUILayout.FloatField("浮遊（m）",song.drift));
            song.spacing=EditorGUILayout.FloatField("字間（m）",song.spacing);song.stagger=Mathf.Max(0,EditorGUILayout.FloatField("文字ごとの時間差（秒）",song.stagger));song.staggerOrder=EditorGUILayout.Popup("時間差の順序",song.staggerOrder,LyricMotion.StaggerOrderNames);
            song.layout=EditorGUILayout.Popup("全行の配置",song.layout,new[]{"横並び","円形","アーチ","らせん"});
            if(song.layout!=0){song.layoutRadius=Mathf.Max(.01f,EditorGUILayout.FloatField("配置半径（m）",song.layoutRadius));song.layoutRotation=EditorGUILayout.Vector3Field("配置面の角度",song.layoutRotation);}
            song.position=EditorGUILayout.Vector3Field("全体の位置",song.position);song.rotation=EditorGUILayout.Vector3Field("全体の角度",song.rotation);
        }
        void DrawFont(string key,ref bool windows,ref string fontName,ref Font font)
        {
            windows=EditorGUILayout.Popup("フォントの選び方",windows?0:1,new[]{"Windowsにインストール済み","AssetsのTTF / OTF"})==0;
            if(!windows){font=(Font)EditorGUILayout.ObjectField("フォント",font,typeof(Font),false);return;}
            if(installedFonts==null)installedFonts=LyricTimelineBuilder.InstalledFonts();
            string search;fontSearches.TryGetValue(key,out search);Vector2 listScroll;fontScrolls.TryGetValue(key,out listScroll);
            EditorGUILayout.BeginHorizontal();GUILayout.Label("検索",GUILayout.Width(36));search=EditorGUILayout.TextField(search??"",GUILayout.ExpandWidth(true));if(GUILayout.Button("再読込",GUILayout.Width(65)))installedFonts=LyricTimelineBuilder.InstalledFonts();EditorGUILayout.EndHorizontal();fontSearches[key]=search;
            favoritesOnly=EditorGUILayout.Toggle("★ お気に入りのみ",favoritesOnly);
            var filtered=installedFonts.Where(n=>(!favoritesOnly||LyricFontFavorites.Contains(n))&&n.IndexOf(search,StringComparison.CurrentCultureIgnoreCase)>=0).OrderByDescending(LyricFontFavorites.Contains).ToArray();
            GUILayout.Label("使用中："+fontName+" / "+filtered.Length+"件",EditorStyles.miniLabel);
            float fontHeight=EditorPrefs.GetFloat("LyricLive.FontListHeight",280);fontHeight=EditorGUILayout.Slider("フォント一覧の高さ",fontHeight,150,500);EditorPrefs.SetFloat("LyricLive.FontListHeight",fontHeight);
            listScroll=EditorGUILayout.BeginScrollView(listScroll,GUILayout.Height(fontHeight));
            var style=new GUIStyle(EditorStyles.miniButton){alignment=TextAnchor.MiddleLeft,fixedHeight=25};
            foreach(string name in filtered){EditorGUILayout.BeginHorizontal();if(GUILayout.Button(LyricFontFavorites.Contains(name)?"★":"☆",GUILayout.Width(28),GUILayout.Height(25)))LyricFontFavorites.Toggle(name);if(GUILayout.Toggle(name==fontName,(name==fontName?"● ":"   ")+name,style,GUILayout.MinWidth(520))&&name!=fontName){fontName=name;GUI.FocusControl(null);MarkChanged();}EditorGUILayout.EndHorizontal();}
            EditorGUILayout.EndScrollView();fontScrolls[key]=listScroll;
        }
        void DrawLineAndCharacter()
        {
            EditorGUILayout.Space();selectedLine=Mathf.Clamp(selectedLine,0,song.lines.Count-1);
            int next=EditorGUILayout.Popup("編集する行",selectedLine,song.lines.Select((l,i)=>(i+1)+" "+l.text).ToArray());
            if(next!=selectedLine){selectedLine=next;selectedCharacter=0;Seek(Mathf.Min(song.lines[next].end-.01f,song.lines[next].start+1));}
            var line=song.lines[selectedLine];line.SyncCharacters();
            editLevel=GUILayout.Toolbar(editLevel,new[]{"行まとめて","文字個別"});
            if(editLevel==0)
            {
                bool fontOverride=EditorGUILayout.Toggle("この行だけ別フォント",line.customFont);
                if(fontOverride!=line.customFont){line.customFont=fontOverride;if(fontOverride){line.useWindowsFont=song.useWindowsFont;line.windowsFont=song.windowsFont;line.font=song.font;}}
                if(line.customFont)DrawFont("line"+selectedLine,ref line.useWindowsFont,ref line.windowsFont,ref line.font);
                else GUILayout.Label("フォント：共通設定を使用",EditorStyles.miniLabel);
                EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button("行の設定を共通値に戻す")){line.customStyle=false;MarkChanged();}
                if(GUILayout.Button("文字個別を外して行に揃える")){foreach(var c in line.characters)c.custom=false;MarkChanged();}
                EditorGUILayout.EndHorizontal();
                int count=line.characters.Count(c=>c.custom);EditorGUILayout.HelpBox((line.customStyle?"行設定を使用中。":"現在は共通値を使用。編集すると行設定になります。")+(count>0?" 個別設定のある "+count+" 文字はそちらが優先されます。":" この行の全ての文字に適用されます。"),MessageType.Info);
                var settings=song.LineStyle(line);
                EditorGUILayout.BeginHorizontal();linePreset=EditorGUILayout.Popup(linePreset,new[]{"3D集合","曲線","円軌道","らせん","震え","グリッチ","ネオン","背景","3Dらせん（軸移動）"});
                if(GUILayout.Button("行にプリセット適用",GUILayout.Width(135))){ApplyPreset(settings,linePreset);SaveLineStyle(line,settings);MarkChanged();}
                EditorGUILayout.EndHorizontal();
                float spacing=line.customStyle?line.spacing:song.spacing,stagger=line.customStyle?line.stagger:song.stagger;int order=line.customStyle?line.staggerOrder:song.staggerOrder;
                EditorGUI.BeginChangeCheck();spacing=EditorGUILayout.FloatField("この行の字間（m）",spacing);stagger=Mathf.Max(0,EditorGUILayout.FloatField("この行の文字時間差（秒）",stagger));order=EditorGUILayout.Popup("この行の時間差の順序",order,LyricMotion.StaggerOrderNames);
                bool layoutChanged=EditorGUI.EndChangeCheck();bool styleChanged=DrawStyle(settings);
                if(layoutChanged||styleChanged){SaveLineStyle(line,settings);line.spacing=spacing;line.stagger=stagger;line.staggerOrder=order;MarkChanged();}
            }
            else
            {
                if(line.characters.Count==0)return;selectedCharacter=Mathf.Clamp(selectedCharacter,0,line.characters.Count-1);
                int columns=Mathf.Max(4,(int)((position.width-60)/42));
                for(int row=0;row<line.characters.Count;row+=columns)
                {
                    EditorGUILayout.BeginHorizontal();for(int i=row;i<Mathf.Min(row+columns,line.characters.Count);i++)
                    {
                        Color previous=GUI.backgroundColor;if(i==selectedCharacter)GUI.backgroundColor=Color.cyan;
                        if(GUILayout.Button((string.IsNullOrWhiteSpace(line.characters[i].character)?"空":line.characters[i].character)+(line.characters[i].custom?"•":""),GUILayout.Width(38),GUILayout.Height(28)))selectedCharacter=i;GUI.backgroundColor=previous;
                    }EditorGUILayout.EndHorizontal();
                }
                var character=line.characters[selectedCharacter];GUILayout.Label("「"+character.character+"」 "+(character.custom?"個別設定":line.customStyle?"行の設定を使用":"共通設定を使用"),EditorStyles.boldLabel);
                if(GUILayout.Button("この文字を行の設定に戻す")){character.custom=false;MarkChanged();}
                var settings=character.custom?character.style.Copy():song.LineStyle(line);
                if(DrawStyle(settings)){character.custom=true;character.style=settings;MarkChanged();}
            }
        }
        void SaveLineStyle(LyricLine line,CharacterStyle settings){if(!line.customStyle){line.spacing=song.spacing;line.stagger=song.stagger;line.staggerOrder=song.staggerOrder;}line.customStyle=true;line.style=settings;}
        static void ApplyPreset(CharacterStyle s,int preset)
        {
            if(preset==0)s.entrance=8;else if(preset==1){s.path=1;s.move=new Vector3(.6f,0,.6f);}else if(preset==2)s.path=2;else if(preset==3){s.path=3;s.move=new Vector3(0,0,1);}else if(preset==4)s.jitter=.02f;else if(preset==5)s.glitch=.65f;else if(preset==6)s.entrance=13;else if(preset==7)s.background=true;else if(preset==8){s.path=LyricMotion.PathHelix;s.move=new Vector3(0,0,1);s.radius=.3f;s.turns=2;s.pathStrength=1;}
        }
        bool DrawStyle(CharacterStyle s)
        {
            EditorGUI.BeginChangeCheck();
            s.height=Mathf.Max(.001f,EditorGUILayout.FloatField("サイズ（mm）",s.height*1000)/1000);s.proportions=EditorGUILayout.Vector2Field("横 / 縦の倍率",s.proportions);
            s.color=EditorGUILayout.ColorField("色",s.color);s.brightness=Mathf.Max(0,EditorGUILayout.FloatField("明るさ",s.brightness));
            s.offset=EditorGUILayout.Vector3Field("配置のずれ（m）",s.offset);s.rotation=EditorGUILayout.Vector3Field("角度（度）",s.rotation);
            s.entrance=EditorGUILayout.Popup("出現",s.entrance,CharacterStyle.EntranceNames);s.exit=EditorGUILayout.Popup("消滅",s.exit,CharacterStyle.ExitNames);
            s.assembleOnEnter=EditorGUILayout.Toggle("粒子の集合を出現に重ねる",s.assembleOnEnter);s.scatterWithExit=EditorGUILayout.Toggle("粒子散開を消滅の動きに重ねる",s.scatterWithExit);
            if(s.exit==9)s.exitDirection=EditorGUILayout.Vector3Field("消滅時の移動量（m）",s.exitDirection);
            s.enter=Mathf.Max(.01f,EditorGUILayout.FloatField("出現時間（秒）",s.enter));s.delay=EditorGUILayout.FloatField("開始のずれ（秒）",s.delay);s.endOffset=EditorGUILayout.FloatField("消滅開始のずれ（秒）",s.endOffset);
            s.move=EditorGUILayout.Vector3Field("表示中の移動量（m）",s.move);s.drift=Mathf.Max(0,EditorGUILayout.FloatField("浮遊（m）",s.drift));s.scatterTime=Mathf.Max(.01f,EditorGUILayout.FloatField("消滅時間（秒）",s.scatterTime));s.scatterDistance=Mathf.Max(0,EditorGUILayout.FloatField("散る距離（m）",s.scatterDistance));
            spatialOpen=EditorGUILayout.Foldout(spatialOpen,"3Dの軌道",true);
            if(spatialOpen)
            {
                s.path=EditorGUILayout.Popup("移動経路",s.path,new[]{"直線","ベジェ曲線","円軌道","らせん","3Dらせん（移動方向を軸に回る）"});
                if(s.path==1){s.curveA=EditorGUILayout.Vector3Field("開始側の曲がり",s.curveA);s.curveB=EditorGUILayout.Vector3Field("終了側の曲がり",s.curveB);}
                if(s.path>=2){s.radius=Mathf.Max(0,EditorGUILayout.FloatField("軌道半径（m）",s.radius));s.turns=EditorGUILayout.FloatField("周回数",s.turns);if(s.path<LyricMotion.PathHelix)s.pathRotation=EditorGUILayout.Vector3Field("軌道面の角度",s.pathRotation);}
                if(s.path==LyricMotion.PathHelix){s.pathStrength=Mathf.Clamp(EditorGUILayout.Slider("動きの強さ（半径に掛ける）",s.pathStrength,0,5),0,5);EditorGUILayout.HelpBox("「表示中の移動量」の向きに進みながら回ります（0のときは奥行きZ方向）。",MessageType.None);}
                s.entryDistance=Mathf.Max(0,EditorGUILayout.FloatField("3D集合の広がり（m）",s.entryDistance));
            }
            effectsOpen=EditorGUILayout.Foldout(effectsOpen,"震え・色ズレ・歪み・背景",true);
            if(effectsOpen){s.jitter=Mathf.Max(0,EditorGUILayout.FloatField("震えの幅（m）",s.jitter));s.frequency=EditorGUILayout.Slider("震えの速さ",s.frequency,.1f,15);s.glitch=EditorGUILayout.Slider("グリッチ",s.glitch,0,1);s.warp=EditorGUILayout.Slider("歪み",s.warp,0,1);s.background=EditorGUILayout.Toggle("矩形背景",s.background);if(s.background)s.backgroundColor=EditorGUILayout.ColorField("背景色",s.backgroundColor);}
            return EditorGUI.EndChangeCheck();
        }
        void DrawExport()
        {
            if(GUILayout.Button("アニメーションだけ更新（FBXは再生成しない）",GUILayout.Height(32)))
                Safe(()=>{string chosen=EditorUtility.OpenFolderPanel("更新するLyrics.animの出力フォルダー",Application.dataPath+"/LyricLiveGenerated","");if(string.IsNullOrEmpty(chosen))return;string full=Path.GetFullPath(chosen).Replace('\\','/'),assets=Path.GetFullPath(Application.dataPath).Replace('\\','/');if(!full.StartsWith(assets+"/",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Assets内のフォルダーを選んでください。");LyricAnimationUpdate.Run(song,"Assets"+full.Substring(assets.Length));message="アニメーションを更新しました。Prefab・Timelineの参照はそのまま使えます。行別Timelineの配置時刻とクリップ長は必要に応じて調整してください。";});
            EditorGUILayout.HelpBox("現在の歌詞設定で、選んだ出力のLyrics.animとLines内を上書きします。出力後に直接編集したアニメーションも置き換わります。文字・フォント変更は新規生成が必要です。『修復』では演出変更は反映されません。",MessageType.Info);
            if(GUILayout.Button("既存の出力を修復・アニメーションを設定"))
                Safe(()=>{string chosen=EditorUtility.OpenFolderPanel("Lyrics.prefabとLetters.fbxがあるフォルダーを選択",Application.dataPath+"/LyricLiveGenerated","");if(string.IsNullOrEmpty(chosen))return;string full=Path.GetFullPath(chosen).Replace('\\','/'),assets=Path.GetFullPath(Application.dataPath).Replace('\\','/');if(!full.StartsWith(assets+"/",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Assets内のフォルダーを選んでください。");string folder="Assets"+full.Substring(assets.Length);LyricPrefabOutput.Repair(folder);message="修復しました："+folder+"/Lyrics_FBX.prefab";});
            EditorGUILayout.HelpBox("平面文字はLyrics.prefab。厚み付きFBX文字はFBXも生成し、Lyrics_FBX.prefabを同じLyrics.animで動かします。FBXだけでなく専用マテリアルとシェーダーも必要です。",MessageType.Info);
            EditorGUILayout.HelpBox("軽量化：直線・静止区間の余分なキーを削減し、表示時間外の文字は描画を停止します。既存出力にも『アニメーションだけ更新』で反映できます。アバター向けの新規生成は分割4・輪郭品質32から確認してください。",MessageType.Info);
            if(GUILayout.Button("PC向け軽量設定（新規生成用）")){song.divisions=4;song.fbxQuality=32;song.bakeFPS=30;message="分割4・輪郭32・30fpsに設定しました。粒子が粗くなるためプレビューで確認してください。形状変更なので新規生成が必要です。";}
            EditorGUILayout.HelpBox("VRC容量はアバター本体・音源を含めSDKのビルド結果で確認してください。編集用.animのサイズとは異なります。PC上限：ダウンロード200MB／展開後500MB（2026年9月確認）。この設定だけで上限内を保証するものではありません。",MessageType.Info);
            song.divisions=EditorGUILayout.IntSlider("演出メッシュの分割数",song.divisions,2,16);
            GUILayout.Label("分割4は分割8の約1/4の頂点数。粒子の細かさも変わります。",EditorStyles.wordWrappedMiniLabel);
            song.bakeFPS=EditorGUILayout.IntPopup("アニメーション密度",song.bakeFPS,new[]{"30fps","60fps"},new[]{30,60});
            exportFbx=EditorGUILayout.Toggle("厚み付きFBX文字と再生用Prefabも生成",exportFbx);
            if(exportFbx)
            {
                song.fbxThickness=Mathf.Max(0,EditorGUILayout.FloatField("FBXの厚み（mm）",song.fbxThickness*1000)/1000);
                song.fbxQuality=EditorGUILayout.IntPopup("FBXの輪郭品質",song.fbxQuality,new[]{"軽量（32）","標準（64）","精細（128）"},new[]{32,64,128});
                EditorGUILayout.HelpBox("標準は従来の約半分の細かさで輪郭を作り、頂点を削減します。細い字体は精細を選んでください。プレビューの『FBX・厚み』も同じ品質になります。",MessageType.Info);
                if(!LyricTimelineBuilder.FbxAvailable)
                {
                    using(new EditorGUI.DisabledScope(packageRequest!=null))if(GUILayout.Button(packageRequest==null?"① Unity公式FBX Exporterを導入":"導入中…"))packageRequest=UnityEditor.PackageManager.Client.Add("com.unity.formats.fbx@5.1.1");
                }
            }
            if(GUILayout.Button("② 生成する（Prefab ＋ .anim"+(exportFbx?" ＋ FBX":"")+"）",GUILayout.Height(34)))
                Safe(()=>{AssetDatabase.SaveAssets();string folder=LyricTimelineBuilder.Export(song,exportFbx);message="生成先："+folder;EditorUtility.RevealInFinder(Path.GetFullPath(folder));});
            EditorGUILayout.HelpBox("出力はAssets/LyricLiveGeneratedの新しいフォルダーです。Lyrics.prefabをTimelineに割り当て、Lyrics.animを置きます。行クリップはLines、FBX文字の再生にはLyrics_FBX.prefabを使用します。",MessageType.Info);
        }
    }
}












