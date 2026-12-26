#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using UI = Maxy.Runtime.GameUI;

// dotnet run -c Release --file tests/Verify-UiVirtualList.cs --artifacts-path work/ui-list
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

int reads = 0;
var items = new UI.VirtualList(1_000_000, i => { reads++; return i.ToString(); }, rowHeight: 28);
Check(items.Window(0, 140) == (0, 6), "first page with one buffered row");
Check(items.Window(28000, 140) == (999, 1006), "middle page with two buffered rows");
Check(items.Window(28001, 140) == (999, 1007), "partial row at both boundaries");
Check(items.Window(29000000, 140) == (999994, 1000000), "clamped final page");
Check(items.Window(0, 0) == (0, 0), "unmeasured viewport");
Check(reads == 0, "constructing the model and computing windows never reads row data");
var version = items.Revision;
items.InvalidateRows();
Check(items.Revision > version, "explicit refresh");
items.SelectedIndex = 123;
items.Count = 1;
Check(items.SelectedIndex == -1 && items.Window(28000, 140) == (0, 1), "shrinking the data resets an invalid selection");
items.Count = 0;
Check(items.Window(100, 140) == (0, 0), "empty list");
items.Count = int.MaxValue;
Check(items.Window(double.MaxValue, 28) == (int.MaxValue - 2, int.MaxValue), "index boundary");
foreach (double invalid in new[] { -1, 0, double.NaN, double.PositiveInfinity })
{
    try { _ = new UI.VirtualList(1, i => "", rowHeight: invalid); }
    catch (ArgumentOutOfRangeException) { Check(true, "invalid row height " + invalid); continue; }
    throw new Exception("Bad row height");
}
