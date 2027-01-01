using System;
using System.Collections.Generic;
using System.Text;
namespace GCCanvas.Patches;

internal static class BattleFlow
{
    internal static bool Fits(int lines,float before,float after) =>
        before>0 && after>0 && float.IsFinite(before) && float.IsFinite(after) &&
        (lines is 4 or 5 ? Math.Abs(after-before)<=1 : lines is 2 or 3 && after<=Math.Min(84,before+1));

    // Each width comes from the already laid-out TMP run. Keep the rich source
    // intact and use offsets only at unprotected word or effect boundaries.
    internal static string Plan(string source, string text, float[] advances, int[] rows,
        int maxRows, float limit, out int expected)
    {
        expected = 0;
        int n = text.Length;
        if (n < 12 || n > 300 || maxRows < 2 || maxRows > 5 || !float.IsFinite(limit) || limit < 100 ||
            advances.Length != n || rows.Length != n || source.Length > 2048) return null;
        bool scroll=maxRows>=4;
        if (rows[0]!=0 || rows[n-1]!=maxRows-1) return null;
        int thirdEnd=scroll ? Array.IndexOf(rows,3) : 0;
        int lastEffect=0;
        var offsets = new int[n+1];
        var cuts = new List<int> {0};
        var width = new float[n+1];
        bool risk = false, korean = false;
        int depth = 0, j = 0;
        var tags = new Stack<string>();
        for (int i=0;i<source.Length;i++)
        {
            char c = source[i];
            if (c == '<')
            {
                int end = source.IndexOf('>', i+1);
                if (end < 0) return null;
                string tag = source.Substring(i+1,end-i-1).Split('=')[0].ToLowerInvariant();
                if (tag.StartsWith("/"))
                {
                    if (tags.Count == 0 || tags.Pop() != tag.Substring(1)) return null;
                }
                else if (tag is "color" or "link" or "b" or "u" or "size" or "i" or "nobr" or "mark") tags.Push(tag);
                else return null;
                i = end;
                continue;
            }
            if (j >= n || c != text[j] || char.IsControl(c) || char.IsSurrogate(c) ||
                !float.IsFinite(advances[j]) || advances[j] <= 0) return null;
            if (j>0 && (rows[j]<rows[j-1] || rows[j]>rows[j-1]+1)) return null;
            if (scroll && j<thirdEnd && c=='/' && depth==0 && tags.Count==0) lastEffect=j+1;
            if (c >= '가' && c <= '힣') korean = true;
            if ("「(（＜【[".Contains(c)) depth++;
            if ("」)）＞】]".Contains(c) && --depth < 0) return null;
            if (j > 0 && rows[j] != rows[j-1] &&
                (c == '/' || (c != ' ' && text[j-1] != ' ' && text[j-1] != '/'))) risk = true;
            width[j+1] = width[j]+advances[j];
            offsets[++j] = i+1;
            if (depth == 0 && tags.Count == 0 && j<n &&
                (c == ' ' || (scroll && c=='・') || (c=='/' && !char.IsDigit(text[j]))) &&
                text[j]!='/' && text[j]!=' ' && !"）)＞】]%,.!?".Contains(text[j])) {
                if (scroll && ("（(＜・".Contains(text[j]) ||
                    (c==' ' && (text.AsSpan(0,j).EndsWith("범위 내 ") ||
                     text.AsSpan(0,j).EndsWith("최대 ") || text.AsSpan(0,j).EndsWith("상한 ") ||
                     text.AsSpan(0,j).EndsWith("위력 ") || text.AsSpan(0,j).EndsWith("사용할 "))))) continue;
                cuts.Add(j);
            }
        }
        if (!korean || j!=n || depth!=0 || tags.Count!=0 || cuts.Count>80) return null;
        int start = Array.IndexOf(rows,maxRows-1);
        if (start<0 || (!risk && width[n]-width[start] >= 110)) return null;
        cuts.Add(n);
        int count = cuts.Count;
        float[,] dp = new float[maxRows+1,count];
        int[,] prev = new int[maxRows+1,count];
        for (int r=0;r<=maxRows;r++)
            for (int k=0;k<count;k++) dp[r,k]=float.PositiveInfinity;
        dp[0,0]=0;
        for (int r=1;r<=maxRows;r++)
        for (int k=1;k<count;k++)
        {
            int z=cuts[k];
            // Keep every complete effect from the first viewport above the fold.
            if (scroll && r==3 && z<lastEffect) continue;
            int end=text[z-1]==' '?z-1:z;
            for (int a=0;a<k;a++)
            {
                float w=width[end]-width[cuts[a]];
                if (w>limit-4 || w<110) continue;
                float gap=1-w/limit;
                float cost=dp[r-1,a]+gap*gap+(z==n || text[z-1]=='/' ? 0 : .135f);
                if (z<n && end>=3 && text.Substring(end-3,3)=="자신의") cost+=.18f;
                if (scroll && r==3 && z<thirdEnd) cost+=.08f;
                if (scroll && z<n && text.AsSpan(0,z).EndsWith("가장 ")) cost+=.18f;
                if (cost<dp[r,k]) { dp[r,k]=cost; prev[r,k]=a; }
            }
        }
        if (!float.IsFinite(dp[maxRows,count-1])) return null;
        var result = new StringBuilder(source);
        for (int r=maxRows,k=count-1;r>1;r--)
        {
            k=prev[r,k];
            int p=offsets[cuts[k]];
            if (source[p-1]==' ') result[p-1]='\n';
            else result.Insert(p,'\n');
        }
        expected=maxRows;
        return result.ToString();
    }
}

// Screen size and canvas scale can settle on different frames. Sample only
// during the bounded transition window, then verify once after settling.
internal sealed class BattleBounds
{
    private int remaining, next;
    private bool sampled, placed, chart;
    private float left, right, width, scale;

    internal void Clear() => remaining=0;
    internal void Begin(int frame)
    {
        remaining=12;
        next=frame;
        sampled=placed=false;
    }
    internal bool Due(int frame) => remaining>0 && frame>=next;
    internal void Miss(int frame)
    {
        remaining--;
        sampled=false;
        next=frame+3;
    }
    internal bool Ready(int frame,float l,float r,float w,float x,bool range)
    {
        if (!Due(frame)) return false;
        if (!float.IsFinite(l) || !float.IsFinite(r) || !float.IsFinite(w) || !float.IsFinite(x)
            || w<=0 || x<=0 || r-l<1184)
        {
            Miss(frame);
            return false;
        }
        remaining--;
        if (!sampled || Math.Abs(left-l)>.25f || Math.Abs(right-r)>.25f ||
            Math.Abs(width-w)>.25f || Math.Abs(scale-x)>.0001f || chart!=range)
        {
            left=l; right=r; width=w; scale=x; chart=range;
            sampled=true;
            placed=false;
            next=frame+3;
            return false;
        }
        if (placed) { Clear(); return false; }
        placed=true;
        next=frame+15;
        return true;
    }
}
