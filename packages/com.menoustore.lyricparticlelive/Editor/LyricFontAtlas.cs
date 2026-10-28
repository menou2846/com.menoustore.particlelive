using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace LyricParticleLive
{
    public sealed class LyricFontAtlas
    {
        public sealed class Group
        {
            public readonly Dictionary<char,CharacterInfo> characters=new Dictionary<char,CharacterInfo>();
            public Rect region=new Rect(0,0,1,1);
            public readonly List<int> lines=new List<int>();
        }
        public Texture2D texture;
        public Group[] lines;
        public static LyricFontAtlas Build(LyricSong song) { return Build(song, null); }

        // lineFont (Font Direction V1): the font a line uses instead of its own, or null for the line's own font. Only the atlas changes; the song is not touched.
        public static LyricFontAtlas Build(LyricSong song, Func<int,LyricFontChoice> lineFont)
        {
            var result=new LyricFontAtlas {lines=new Group[song.lines.Count]};
            var byKey=new Dictionary<string,Group>();var groups=new List<Group>();var images=new List<Texture2D>();
            try
            {
                for(int i=0;i<song.lines.Count;i++)
                {
                    bool windows;string name;Font asset;Source(song,i,lineFont,out windows,out name,out asset);
                    string key=windows?"Windows:"+name:"Asset:"+(asset?asset.GetInstanceID():0);
                    Group group;if(!byKey.TryGetValue(key,out group)){group=new Group();byKey[key]=group;groups.Add(group);}
                    group.lines.Add(i);result.lines[i]=group;
                }
                foreach(var group in groups)
                {
                    bool windows;string name;Font font;Source(song,group.lines[0],lineFont,out windows,out name,out font);
                    if(windows)
                    {
                        if(!LyricTimelineBuilder.InstalledFonts().Contains(name))throw new InvalidOperationException("Windowsにフォントが見つかりません: "+name);
                        font=Font.CreateDynamicFontFromOSFont(name,64);
                    }
                    try
                    {
                        if(!font || !font.dynamic)throw new InvalidOperationException((group.lines[0]+1)+"行目のフォントを指定してください。AssetsフォントはDynamicが必要です。");
                        string all=new string(group.lines.SelectMany(i=>song.lines[i].text).Distinct().ToArray());
                        foreach(char c in all)if(char.IsSurrogate(c)||(!char.IsWhiteSpace(c)&&!font.HasCharacter(c)))
                            throw new InvalidOperationException("フォント「"+(windows?name:font.name)+"」で表示できない文字: "+c);
                        font.RequestCharactersInTexture(all,64,FontStyle.Normal);
                        foreach(char c in all)
                        {
                            CharacterInfo info;if(!font.GetCharacterInfo(c,out info,64,FontStyle.Normal))throw new InvalidOperationException("文字画像を作れません: "+c);
                            group.characters[c]=info;
                        }
                        images.Add(Copy(font.material.mainTexture));
                    }
                    finally {if(windows && font)Object.DestroyImmediate(font);}
                }
                if(images.Count==1){result.texture=images[0];images.Clear();}
                else
                {
                    result.texture=new Texture2D(2,2,TextureFormat.RGBA32,false,true) {name="GlyphAtlas",wrapMode=TextureWrapMode.Clamp};
                    var regions=result.texture.PackTextures(images.ToArray(),2,8192,false);
                    for(int i=0;i<groups.Count;i++)groups[i].region=regions[i];
                }
                return result;
            }
            catch {if(result.texture)Object.DestroyImmediate(result.texture);throw;}
            finally {foreach(var tex in images)Object.DestroyImmediate(tex);}
        }
        // The font of line i: the role font when lineFont gives one, else the line's own font, else the song's.
        static void Source(LyricSong song,int i,Func<int,LyricFontChoice> lineFont,out bool windows,out string name,out Font font)
        {
            var line=song.lines[i];var role=lineFont==null?null:lineFont(i);
            if(role!=null){windows=role.useWindowsFont;name=role.windowsFont;font=role.font;return;}
            windows=line.customFont?line.useWindowsFont:song.useWindowsFont;
            name=line.customFont?line.windowsFont:song.windowsFont;font=line.customFont?line.font:song.font;
        }
        static Texture2D Copy(Texture source)
        {
            var rt=RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var previous=RenderTexture.active;
            try
            {
                Graphics.Blit(source,rt);RenderTexture.active=rt;
                var tex=new Texture2D(source.width,source.height,TextureFormat.RGBA32,false,true) {name="GlyphAtlas",wrapMode=TextureWrapMode.Clamp};
                tex.ReadPixels(new Rect(0,0,source.width,source.height),0,0);tex.Apply();return tex;
            }
            finally {RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);}
        }
    }
}
