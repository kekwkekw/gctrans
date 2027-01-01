using System;
using System.Collections.Generic;
using System.Text;
using GCCanvas.Services;
using HarmonyLib;
using UnityEngine;
#if GCCANVAS_ANDROID
using Il2CppTMPro;
using Il2CppGc.Battle.UI;
#else
using TMPro;
using Gc.Battle.UI;
#endif
namespace GCCanvas.Patches;

[HarmonyPatch]
internal static class BattlePanel
{
    private sealed class State
    {
        internal RectTransform Info, Window;
        internal TMP_Text Text;
        internal string Input, Output;
        internal bool Active, Pending, FlowPending;
        internal int Due, W, H;
        internal Rect Safe;
        internal readonly BattleBounds Bounds = new();
        internal readonly List<Action> Undo = new();
        internal void UndoLayout()
        {
            for (int i=Undo.Count-1;i>=0;i--) { try { Undo[i](); } catch { } }
            Undo.Clear();
        }
        internal void Restore()
        {
            UndoLayout();
            Bounds.Clear();
            bool refresh=Output!=null;
            Input=Output=null;
            Active=Pending=FlowPending=false;
            if (refresh && Text!=null) { Text.havePropertiesChanged=true; Text.SetVerticesDirty(); }
        }
        internal void Move(RectTransform rect,float dx,float dy=0)
        {
            var v=rect.anchoredPosition;
            Undo.Add(()=>{if(rect!=null)rect.anchoredPosition=v;});
            rect.anchoredPosition=new Vector2(v.x+dx,v.y+dy);
        }
        internal void Resize(RectTransform rect,float size)
        {
            var v=rect.sizeDelta;
            Undo.Add(()=>{if(rect!=null)rect.sizeDelta=v;});
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,size);
        }
        internal void Compact(string name,float center,float width,float label)
        {
            var r=Child(Info,name);
            if (r==null || !r.gameObject.activeSelf) return;
            Move(r,center-X(Info,r)-Info.rect.width/2);
            Resize(r,width);
            if (label<=0) return;
            var title=Child(r,"TitleS");
            var val=Child(r,"Value");
            if (title==null || val==null) throw new InvalidOperationException();
            Resize(title,label);
            Resize(val,label==100?55.1f:92.6f);
            Move(val,(width-val.rect.width)/2-X(r,val));
        }
    }
    private static readonly List<State> Slots = new();
    private static RectTransform top;
    private static bool warned;
    private static void Warn(Exception ex)
    {
        if (!warned) { warned=true; Logger.Warn("[BattlePanel] original retained "+ex.GetType().Name); }
    }

    [HarmonyPatch(typeof(SkillInfo),nameof(SkillInfo.Setup)), HarmonyPostfix]
    private static void Setup(SkillInfo __instance)
    {
        try
        {
            var label=__instance._detailText?._text;
            var window=__instance.GetComponent<RectTransform>();
            if (window==null) return;
            var info=Child(window,"SkillInfo");
            if (info==null || !window.name.StartsWith("SkillInfoWindow",StringComparison.Ordinal) ||
                label==null || info.Find("SkillDescription/Viewport/Content/TextContent")!=label.transform) return;
            State s=null;
            foreach(var item in Slots) if(item.Info==info) { s=item; break; }
            if (s==null)
            {
                if (Slots.Count>=8) return;
                s=new State {Info=info,Window=window};
                Slots.Add(s);
            }
            s.Restore();
            s.Text=label;
            s.Pending=s.FlowPending=true;
            s.Due=Time.frameCount+2;
#if PANEL_QA
            Logger.Info("[BattlePanel] setup "+info.name+" "+window.parent.name);
#endif
        }
        catch(Exception ex){Warn(ex);}
    }

    internal static string Display(TMP_Text label,string value)
    {
        foreach (var s in Slots)
        {
            if (s.Text!=label) continue;
            if (s.Input!=value) {s.Input=value; s.Output=null; s.Pending=s.FlowPending=true;}
            return s.Output??value;
        }
        return value;
    }
    internal static void Clear()
    {
        foreach(var s in Slots) s.Restore();
        Slots.Clear();
        top=null;
    }
    internal static void Tick()
    {
        if (Slots.Count==0 || Time.frameCount%3!=0) return;
        for(int i=Slots.Count-1;i>=0;i--)
        {
            var s=Slots[i];
            try
            {
                if(s.Text==null || s.Info==null || s.Window==null) {s.Restore();Slots.RemoveAt(i);continue;}
                if(!s.Info.gameObject.activeInHierarchy || !TranslationState.IsEnabled)
                {
                    if (s.Active) s.Restore();
                    continue;
                }
                if (Time.frameCount<s.Due) continue;
                int w=Screen.width, h=Screen.height;
                var safe=Screen.safeArea;
                if (!s.Active || s.Pending || s.W!=w || s.H!=h || s.Safe!=safe)
                {
                    s.UndoLayout();
                    s.Bounds.Begin(Time.frameCount);
                    s.W=w; s.H=h; s.Safe=safe;
                    // A scale change alone must not restart a scrolling description.
                    if (!s.Active) s.FlowPending=true;
                    s.Active=true;
                    s.Pending=false;
                }
                // Waiting for TMP must not restart the bounded position search.
                if (s.FlowPending && s.Text.isActiveAndEnabled)
                {
                    s.Input=s.Output=null;
                    Flow(s);
                    // ForceMeshUpdate may synchronously call Display for this same flow.
                    s.Pending=s.FlowPending=false;
                }
                if (s.Bounds.Due(Time.frameCount)) Measure(s);
            }
            catch(Exception ex){s.Restore();Slots.RemoveAt(i);Warn(ex);}
        }
    }

    private static RectTransform Child(RectTransform t,string path) => t.Find(path)?.GetComponent<RectTransform>();
    private static float X(RectTransform root,RectTransform t) =>
        root.InverseTransformPoint(t.TransformPoint(t.rect.center)).x;
    private static void Measure(State s)
    {
        if (top==null || !top.gameObject.activeInHierarchy)
        {
            var anchor=GameObject.Find("UITimeScalePrefab");
            if (anchor!=null) top=anchor.transform.parent.GetComponent<RectTransform>();
            if (top==null || !top.gameObject.activeInHierarchy)
                foreach(var tr in UnityEngine.Object.FindObjectsOfType<RectTransform>())
                    if (tr.name.StartsWith("UITimeScalePrefab",StringComparison.Ordinal))
                    {top=tr.parent.GetComponent<RectTransform>();break;}
        }
        if (top==null) { s.Bounds.Miss(Time.frameCount); return; }
        var root=s.Window;
        var range=Child(root,"Range");
        var area=range==null ? null : Child(range,"RangeArea");
        bool chart=area!=null && area.gameObject.activeInHierarchy;
        float l=float.MinValue, r=float.MaxValue;
        for(int i=0;i<top.childCount;i++)
        {
            var t=top.GetChild(i).GetComponent<RectTransform>();
            if(t==null || !t.gameObject.activeInHierarchy) continue;
            var n=t.name;
            if(n.StartsWith("UIAuto") || n.StartsWith("UITimeScale") || n.StartsWith("UIAnimCut"))
                l=Math.Max(l,X(root,t)+82);
            // The skip container remains active during targeted skill selection.
            // Its buttons are only used outside this modal.
            if(n.StartsWith("UICancel"))
                r=Math.Min(r,X(root,t)-82);
        }
        #if PANEL_QA
        Logger.Info($"[BattlePanel] leftLimit={l:F0} rightLimit={r:F0} chart={chart} origin={X(root,s.Info):F0}");
#endif
        if(l==float.MinValue || r==float.MaxValue)
        {
            s.Bounds.Miss(Time.frameCount);
            return;
        }
        if (!s.Bounds.Ready(Time.frameCount,l,r,root.rect.width,root.lossyScale.x,chart)) return;
        s.UndoLayout();
        Layout(s,root,range,chart,l,r);
    }

    private static void Layout(State s,RectTransform root,RectTransform range,bool chart,float l,float r)
    {
        float left=X(root,s.Info)-670, space=r-l;
        float full=chart?348:0;
        if(left>=l && left+1340<=r && (!chart || X(root,range)-160>=l)) return;
        if(space<1184) return;
        bool lower=chart && space<1532;
        if(lower)full=0;
        bool compact=space<1340+full;
        float width=compact?1184:1340;
        float pos=Math.Clamp(left,l+full,r-width);
        if(compact)
        {
            var special=Child(s.Info,"FrameM");
            var title=Child(s.Info,"SkillTitle")?.GetComponent<TMP_Text>();
            if (title!=null && title.renderedWidth>646) return;
            if(special!=null && special.gameObject.activeInHierarchy &&
                special.GetComponentInChildren<TMP_Text>()!=null) return;
            s.Compact("TablePassion",771,170,100);
            s.Compact("TableCoolTime",771,170,100);
            s.Compact("TableHitRate",948.5f,165,60);
            s.Compact("TableCltRate",948.5f,165,60);
            s.Compact("TableElement",1112.5f,143,0);
        }
        s.Move(s.Info,pos-left);
        if(chart)
        {
            if(lower)
            {
                var scale=range.localScale;
                s.Undo.Add(()=>{if(range!=null)range.localScale=scale;});
                range.localScale=new Vector3(.75f,.75f,1);
                float y=root.InverseTransformPoint(range.TransformPoint(range.rect.center)).y;
                float baseY=root.InverseTransformPoint(s.Info.TransformPoint(s.Info.rect.center)).y;
                s.Move(range,l-132-X(root,range),baseY-138-y);
            }
            else s.Move(range,pos-188-X(root,range));
        }
#if PANEL_QA
        Logger.Info($"[BattlePanel] space={space:F0} left={left:F0} pos={pos:F0} compact={compact} range={chart} lower={lower}");
#endif
    }
    private static void Flow(State s)
    {
        var t=s.Text;
        t.ForceMeshUpdate(false,true);
        var ti=t.textInfo;
        int n=ti.characterCount, lines=ti.lineCount;
#if PANEL_QA
        Logger.Info($"[BattlePanel] before={lines} chars={n} source={s.Input?.Length} width={t.rectTransform.rect.width} pt={t.fontSize}");
#endif
        if (s.Input==null || lines<2 || lines>5 || n<12 || n>300) return;
        var sb=new StringBuilder(n);
        var advance=new float[n];
        var rows=new int[n];
        var chars=ti.characterInfo;
        for(int i=0;i<n;i++)
        {
            var ch=chars[i];
            sb.Append(ch.character);
            advance[i]=ch.xAdvance-ch.origin;
            rows[i]=ch.lineNumber;
        }
        float height=ti.lineInfo[0].ascender-ti.lineInfo[lines-1].descender;
        s.Output=BattleFlow.Plan(s.Input,sb.ToString(),advance,rows,lines,t.rectTransform.rect.width,out int expected);
#if PANEL_QA
        Logger.Info("[BattlePanel] plan="+(s.Output??s.Input).Replace("\n","|"));
#endif
        if (s.Output==null) return;
        t.ForceMeshUpdate(false,true);
        ti=t.textInfo;
        if(ti.lineCount!=expected || ti.characterCount==0 ||
            !BattleFlow.Fits(lines,height,ti.lineInfo[0].ascender-ti.lineInfo[expected-1].descender))
        {
            s.Output=null;
            t.ForceMeshUpdate(false,true);
        }
#if PANEL_QA
        Logger.Info($"[BattlePanel] used={s.Output!=null} lines={t.textInfo.lineCount} height={height}");
#endif
    }
}
