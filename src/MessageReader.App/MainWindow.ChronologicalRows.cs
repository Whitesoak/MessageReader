using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MessageReader.Core;

namespace MessageReader.App;

public partial class MainWindow
{
    // When inline details change row heights, DataGrid can measure the whole source.
    // Keep a moving buffer around the viewport and give the scrollbar global indices.
    private sealed class ChronologicalRows(MainWindow owner, IReadOnlyList<CanFrame> frames, bool relative)
    {
        private readonly HashSet<int> exceptions = [];
        private bool expandAll;
        public int Count => frames.Count;
        public int Start { get; private set; }
        public TraceRow[] Rows { get; private set; } = [];
        public TraceRow? Selected { get; set; }
        public int IndexAt(double time) => Recording.FrameIndexAt(frames, time);
        public bool Expanded(int index) => expandAll != exceptions.Contains(index);
        public void SetExpanded(int index, bool expanded)
        {
            if (expanded == expandAll) exceptions.Remove(index);
            else exceptions.Add(index);
        }
        public void SetAll(bool expanded)
        {
            expandAll = expanded;
            exceptions.Clear();
        }

        public TraceRow? At(int index) => (uint)(index - Start) < Rows.Length ? Rows[index - Start] : null;

        public bool MoveNear(int index)
        {
            int length = Math.Min(Count, 256);
            int start = Math.Clamp(index - length / 2, 0, Count - length);
            if (Rows.Length == length && (start == Start ||
                (index >= Start + length / 4 && index < Start + 3 * length / 4))) return false;
            var next = new TraceRow[length];
            for (int i = 0; i < length; i++)
            {
                int n = start + i;
                if (At(n) is { } existing) { next[i] = existing; continue; }
                var frame = frames[n];
                var row = owner.CreateTraceRow(frame);
                row.Update(frame, frame, n, relative ? n == 0 ? null : frame.Time - frames[n - 1].Time : frame.Time);
                owner.ApplyExpansion(row);
                next[i] = row;
            }
            Start = start;
            Rows = next;
            return true;
        }
    }

    private void BindTraceRows(ChronologicalRows? rows)
    {
        bool external = rows != null && rows.Count > rows.Rows.Length;
        TraceScroll.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
        TraceGrid.Margin = new Thickness(0, 0, external ? TraceScroll.Width : 0, 0);
        TraceGrid.VerticalScrollBarVisibility = external ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
        if (rows == null) { TraceGrid.ItemsSource = traceRows; return; }
        TraceGrid.ItemsSource = rows.Rows;
        TraceGrid.SelectedItem = rows.Selected is { } selected ? rows.At(selected.FrameIndex) : null;
    }

    private void SyncTraceScroll(ChronologicalRows rows, ScrollViewer viewer)
    {
        if (viewer.ExtentHeight <= 0) return;
        double scale = rows.Rows.Length / viewer.ExtentHeight;
        double visible = viewer.ViewportHeight * scale;
        TraceScroll.ViewportSize = visible;
        TraceScroll.LargeChange = Math.Max(1, visible - 1);
        TraceScroll.Maximum = Math.Max(0, rows.Count - visible);
        TraceScroll.Value = rows.Start + viewer.VerticalOffset * scale;
    }

    private void TraceScroll_Scroll(object sender, ScrollEventArgs e)
    {
        if (e.ScrollEventType == ScrollEventType.EndScroll || chronologicalRows is not { } rows ||
            ScrollViewerInside(TraceGrid) is not { } viewer || rows.Rows.Length == 0) return;
        StopScrolling();
        refreshingTrace = true;
        try
        {
            if (rows.MoveNear((int)e.NewValue))
            {
                BindTraceRows(rows);
                TraceGrid.UpdateLayout();
            }
            viewer.ScrollToVerticalOffset((e.NewValue - rows.Start) * viewer.ExtentHeight / rows.Rows.Length);
        }
        finally { refreshingTrace = false; }
    }

    private void TraceGrid_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (chronologicalRows is not { } rows || TraceScroll.Visibility != Visibility.Visible ||
            e.OriginalSource is not ScrollViewer viewer || viewer != ScrollViewerInside(TraceGrid)) return;
        SyncTraceScroll(rows, viewer);
        if (refreshingTrace || e.VerticalChange == 0 || viewer.ScrollableHeight <= 0) return;
        bool nearStart = rows.Start > 0 && viewer.VerticalOffset < viewer.ScrollableHeight * .15;
        bool nearEnd = rows.Start + rows.Rows.Length < rows.Count && viewer.VerticalOffset > viewer.ScrollableHeight * .85;
        if (!nearStart && !nearEnd) return;

        // Keep a visible row at the same pixel even when some details are open.
        for (int i = 0; i < rows.Rows.Length; i++)
        {
            if (TraceGrid.ItemContainerGenerator.ContainerFromIndex(i) is not DataGridRow container) continue;
            double y = container.TranslatePoint(new Point(), viewer).Y;
            if (y + container.ActualHeight <= 0) continue;
            int anchor = rows.Start + i;
            if (!rows.MoveNear(anchor)) return;
            refreshingTrace = true;
            try
            {
                double oldOffset = viewer.VerticalOffset;
                BindTraceRows(rows);
                TraceGrid.ScrollIntoView(rows.At(anchor));
                TraceGrid.UpdateLayout();
                if (TraceGrid.ItemContainerGenerator.ContainerFromIndex(anchor - rows.Start) is DataGridRow moved)
                {
                    double offset = viewer.VerticalOffset + moved.TranslatePoint(new Point(), viewer).Y - y;
                    viewer.ScrollToVerticalOffset(offset);
                    if (scrolling == viewer)
                    {
                        originOffset += offset - oldOffset;
                        targetOffset += offset - oldOffset;
                    }
                }
            }
            finally { refreshingTrace = false; }
            return;
        }
    }
}
