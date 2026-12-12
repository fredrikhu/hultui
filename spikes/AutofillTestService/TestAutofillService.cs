using Android.App.Assist;
using Android.OS;
using Android.Service.Autofill;
using Android.Views.Autofill;
using Android.Widget;
using Log = Android.Util.Log;

namespace AutofillTestService;

/// <summary>
/// A password manager for the emulator (docs/design/AUTOFILL.md §7): each fill request's fields go
/// to logcat (tag AutofillTest) with their hints and input types, never their values, and the
/// answer is one login for the username and password fields it finds, shown as a list under the
/// field. With a save info for both, so the offer to save can be tried.
/// </summary>
[Service(Name = "org.hultui.autofilltest.TestAutofillService", Label = "HultUI test autofill",
    Permission = "android.permission.BIND_AUTOFILL_SERVICE", Exported = true)]
[IntentFilter(["android.service.autofill.AutofillService"])]
public sealed class TestAutofillService : AutofillService
{
    private const string Tag = "AutofillTest";

    public override void OnFillRequest(FillRequest request, CancellationSignal cancellationSignal, FillCallback callback)
    {
        var contexts = request.FillContexts;
        if (contexts.Count == 0 || contexts[^1].Structure is not { } structure)
        {
            callback.OnSuccess(null);
            return;
        }
        Log.Info(Tag, $"fill request from {structure.ActivityComponent?.FlattenToShortString()}");
        AutofillId? user = null, password = null;
        for (int i = 0; i < structure.WindowNodeCount; i++)
            if (structure.GetWindowNodeAt(i)?.RootViewNode is { } root) Walk(root, ref user, ref password);
        Log.Info(Tag, $"answered: user {user is not null}, password {password is not null}");
        if (user is null && password is null)
        {
            callback.OnSuccess(null);
            return;
        }

        var shown = new RemoteViews(PackageName, global::Android.Resource.Layout.SimpleListItem1);
        shown.SetTextViewText(global::Android.Resource.Id.Text1, "HultUI test login");
#pragma warning disable CA1422, CS0618 // the builders Android 13 deprecated; the emulator and the phones run them
        var dataset = new Dataset.Builder(shown);
        if (user is not null) dataset.SetValue(user, AutofillValue.ForText("test-user"));
        if (password is not null) dataset.SetValue(password, AutofillValue.ForText("test-secret"));
#pragma warning restore CA1422, CS0618
        AutofillId[] saved = [.. new[] { user, password }.OfType<AutofillId>()];
        var response = new FillResponse.Builder()
            .AddDataset(dataset.Build())
            .SetSaveInfo(new SaveInfo.Builder(SaveDataType.Username | SaveDataType.Password, saved).Build()!)
            .Build();
        callback.OnSuccess(response);
    }

    public override void OnSaveRequest(SaveRequest request, SaveCallback callback)
    {
        Log.Info(Tag, "save request");
        callback.OnSuccess();
    }

    /// <summary>Logs each field (an editable node) and finds the first username and password.</summary>
    private static void Walk(AssistStructure.ViewNode node, ref AutofillId? user, ref AutofillId? password)
    {
        var hints = node.GetAutofillHints() ?? [];
        if (node.AutofillType == global::Android.Views.AutofillType.Text)
            Log.Info(Tag, $"    {node.ClassName} id={node.AutofillId} hints=[{string.Join(",", hints)}] " +
                $"input=0x{(int)node.InputType:x8} focused={node.IsFocused} hint='{node.Hint}'");
        if (hints.Contains(global::Android.Views.View.AutofillHintUsername)) user ??= node.AutofillId;
        if (hints.Contains(global::Android.Views.View.AutofillHintPassword)) password ??= node.AutofillId;
        for (int i = 0; i < node.ChildCount; i++)
            if (node.GetChildAt(i) is { } child) Walk(child, ref user, ref password);
    }
}
