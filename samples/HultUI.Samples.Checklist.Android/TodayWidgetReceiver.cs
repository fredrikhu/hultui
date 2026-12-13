using Android.App;
using Android.Content;
using HultUI.Platform.Android;

namespace ChecklistSample.Android;

/// <summary>The "Today" widget's receiver (docs/design/WIDGETS.md §5.1): one line, with Android's
/// attributes and the widget's provider XML (<c>Resources/xml/today_widget.xml</c>). Not exported: the
/// launcher's updates and the widget's own presses still reach it.</summary>
[BroadcastReceiver(Label = "Today", Exported = false)]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/today_widget")]
public sealed class TodayWidgetReceiver : HultUIWidget<TodayWidget>;
