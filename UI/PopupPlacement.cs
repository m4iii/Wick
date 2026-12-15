using System.Runtime.InteropServices;

namespace Wick;

static class PopupPlacement
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint window,uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window,out Rect rect);

    // Reusing an already topmost window does not guarantee it is first in its group.
    // Raise our own window once per opening, without activating it or moving its owner.
    internal static void Raise(nint window)
    {
        const uint noSize=1,noMove=2,noActivate=0x10,noOwnerZOrder=0x200;
        SetWindowPos(window,-1,0,0,0,0,noSize|noMove|noActivate|noOwnerZOrder);
    }

    // Sample the visible interior rather than guessing shell window classes or captions.
    internal static Rectangle Cover(nint window,Rectangle bounds)
    {
        int inset=Math.Min(16,Math.Min(bounds.Width,bounds.Height)/4);
        Span<int> xs=stackalloc int[]{bounds.Right-inset,bounds.Left+inset,bounds.Left+bounds.Width/2};
        Span<int> ys=stackalloc int[]{bounds.Top+bounds.Height/2,bounds.Top+inset,bounds.Bottom-inset};
        Rectangle largest=Rectangle.Empty;
        long area=0;
        foreach(int x in xs)
        foreach(int y in ys)
        {
            nint hit=WindowFromPoint(new Point(x,y));
            if(hit==0 || hit==window)continue;
            nint root=GetAncestor(hit,2); // GA_ROOT
            if(root==0 || root==window || !GetWindowRect(root,out var rect))continue;
            var frame=Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
            var overlap=Rectangle.Intersect(bounds,frame);
            long size=(long)overlap.Width*overlap.Height;
            if(size>area){area=size;largest=frame;}
        }
        return largest;
    }

    internal static Rectangle Avoid(Rectangle preferred,Rectangle work,Rectangle cover,int gap)
    {
        if(cover.IsEmpty || !preferred.IntersectsWith(cover))return preferred;
        // Preserve the taskbar edge and scale whenever there is room alongside a flyout.
        Rectangle left=new(cover.Left-gap-preferred.Width,preferred.Y,preferred.Width,preferred.Height);
        Rectangle right=new(cover.Right+gap,preferred.Y,preferred.Width,preferred.Height);
        Rectangle above=new(preferred.X,cover.Top-gap-preferred.Height,preferred.Width,preferred.Height);
        Rectangle below=new(preferred.X,cover.Bottom+gap,preferred.Width,preferred.Height);
        if(work.Contains(left) && (!work.Contains(right) || preferred.X-left.X<=right.X-preferred.X))return left;
        if(work.Contains(right))return right;
        if(work.Contains(above) && (!work.Contains(below) || preferred.Y-above.Y<=below.Y-preferred.Y))return above;
        if(work.Contains(below))return below;
        return preferred;
    }
}
