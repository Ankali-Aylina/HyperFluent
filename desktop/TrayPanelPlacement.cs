using Windows.Graphics;

namespace HyperFluent.Desktop;

internal static class TrayPanelPlacement
{
    internal static RectInt32 Bounds(RectInt32 monitor, RectInt32 localWork, System.Drawing.Point? anchor,
        int width, int height, int margin)
    {
        var work = new RectInt32(monitor.X + localWork.X, monitor.Y + localWork.Y, localWork.Width, localWork.Height);
        int right = work.X + work.Width, bottom = work.Y + work.Height;
        width = Math.Min(width, work.Width - 2 * margin);
        height = Math.Min(height, work.Height - 2 * margin);
        int maxLeft = right - margin - width, maxTop = bottom - margin - height;
        if (anchor is not { } point) return new(maxLeft, maxTop, width, height);

        bool autoHide = work.Width == monitor.Width && work.Height == monitor.Height;
        int leftGap = autoHide || work.X > monitor.X ? point.X - work.X : int.MaxValue;
        int rightGap = autoHide || right < monitor.X + monitor.Width ? right - point.X : int.MaxValue;
        int topGap = autoHide || work.Y > monitor.Y ? point.Y - work.Y : int.MaxValue;
        int bottomGap = autoHide || bottom < monitor.Y + monitor.Height ? bottom - point.Y : int.MaxValue;
        int left = point.X - width / 2, top = point.Y - height / 2;
        if (Math.Min(leftGap, rightGap) < Math.Min(topGap, bottomGap))
            left = leftGap < rightGap ? point.X + margin : point.X - margin - width;
        else
            top = topGap < bottomGap ? point.Y + margin : point.Y - margin - height;
        return new(Math.Clamp(left, work.X + margin, maxLeft), Math.Clamp(top, work.Y + margin, maxTop), width, height);
    }
}
