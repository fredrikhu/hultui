using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Platform;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using HultUI.RichText.Markdown;
using Junction.GitLab;
using Junction.Theme;

namespace Junction;

/// <summary>
/// The Markdown editors — a merge request's description, a review comment, a reply: rich text
/// offering only Markdown's formats, since GitLab is sent Markdown, under one formatting bar.
/// </summary>
public partial class JunctionApp
{
    private static readonly IReadOnlyList<RichTextCommand?> MarkdownBarCommands =
    [
        RichTextCommand.Bold, RichTextCommand.Italic, RichTextCommand.Strike, RichTextCommand.Code,
        RichTextCommand.Link, null,
        RichTextCommand.Heading2, RichTextCommand.BulletList, RichTextCommand.NumberedList,
        RichTextCommand.TaskList, RichTextCommand.Quote, RichTextCommand.CodeBlock, null,
        RichTextCommand.Table,
    ];

    /// <summary>The formatting bar of the editor <paramref name="editor"/> points at.</summary>
    private RichTextToolbar MarkdownBar(Ref<RichTextEditorElement> editor) => new(editor, MarkDirty)
    {
        Commands = MarkdownBarCommands,
        ButtonSize = 26f,
        Icon = command => command switch
        {
            RichTextCommand.Link => Ui.Icon(Icons.LinkSimple, 14f, Nocturne.On(0.8)),
            RichTextCommand.Code => Ui.Icon(Icons.Code, 14f, Nocturne.On(0.8)),
            RichTextCommand.TaskList => Ui.Icon(Icons.ListChecks, 14f, Nocturne.On(0.8)),
            RichTextCommand.Table => Ui.Icon(Icons.Table, 14f, Nocturne.On(0.8)),
            _ => null,
        },
    };

    /// <summary>An editor of <paramref name="document"/> as Markdown, its links edited through
    /// <paramref name="bar"/>; <paramref name="onScreen"/> points at the one on screen. Pictures
    /// load as the Markdown view of <paramref name="repoPath"/> loads them: uploads through the
    /// account, the rest plainly, one cache for both. One arriving rebuilds, and the editor asks
    /// again. One pasted is uploaded to the project, and the editor holds its place until it is
    /// there (<see cref="AddingPicture"/>).</summary>
    /// <param name="changed">The document as typed.</param>
    /// <param name="selectionChanged">The caret or the selection moved — so the bar's buttons
    /// follow it. A typed character raises both, in one event: hand both a rebuild that
    /// coalesces (a signal write, <see cref="RerenderView"/>), not <c>MarkDirty</c>, which
    /// builds at once and so built every character twice. Raised too when a picture's upload
    /// starts and when it ends.</param>
    /// <param name="pictureFailed">Told why a pasted picture could not be uploaded, and null when
    /// another is pasted: what was said of the one before is over.</param>
    private RichTextEditorElement MarkdownEditor(RichDocument document, RichTextToolbar bar,
        Ref<RichTextEditorElement> onScreen, string repoPath,
        Action<RichDocument> changed, Action selectionChanged, Action<string?> pictureFailed)
    {
        var cx = MdContextFor(repoPath);
        var editor = RichTextEditor.New(document)
            .Features(RichMarkdown.Features)
            .OnDocumentChanged(changed)
            .OnSelectionChanged(selectionChanged)
            .OnLinkRequested(bar.OpenLinkEditor)
            .OnLinkActivated(OpenUrl)
            .Images(url => MdPictureFor(ResolveMarkdownUrl(url, cx.Remote), cx).Source)
            .SpellCheck(RepoWords(repoPath))
            .TextColor(Nocturne.Text);
        if (cx.Remote is { } remote)
            editor.OnImagePasted(async (picture, ct) =>
            {
                var pastedIn = onScreen.Current;
                pictureFailed(null);
                try { return await UploadPicture(remote, picture, ct); }
                catch (OperationCanceledException) when (pastedIn is null || !_window.IsInTree(pastedIn))
                {
                    // Not an Undo: the editor is gone, scrolled away with its row of the diff.
                    pictureFailed(PictureNotUploaded + "the text left the screen meanwhile");
                    throw;
                }
            }, ex => pictureFailed(PictureNotUploaded + ex.Message));
        return editor;
    }

    // ── Pasted pictures ──────────────────────────────────────────────────────────────

    private const string PictureNotUploaded = "Could not upload the picture: ", UploadingPicture = "Uploading picture…";

    /// <summary>Whether <paramref name="message"/> says that a picture could not be uploaded.</summary>
    private static bool IsPictureFailure(string? message) => message?.StartsWith(PictureNotUploaded, StringComparison.Ordinal) == true;

    /// <summary>Whether a picture pasted into the editor <paramref name="editor"/> points at is still
    /// being uploaded: the document is without it until then.</summary>
    private static bool AddingPicture(Ref<RichTextEditorElement> editor) => editor.Current is { IsAddingImages: true };

    /// <summary>What the submits ask first: true, and said to the user, while what they would send is
    /// without a picture that was pasted.</summary>
    private bool WaitsForPicture(Ref<RichTextEditorElement> editor)
    {
        if (!AddingPicture(editor)) return false;
        Flash("The picture is still uploading");
        return true;
    }

    /// <summary>Puts a pasted picture among <paramref name="remote"/>'s uploads, as GitLab's own pages
    /// do, and answers the picture the document links it as. Throws with what to tell the user.</summary>
    private async Task<RichImage?> UploadPicture(GitLabRemote remote, RichImageData picture, CancellationToken ct)
    {
        if (_gitlab.ClientFor(remote.Host) is not { } client) throw new IOException($"sign in to {remote.Host} again");
        // The name a browser gives a pasted picture.
        var name = picture.MimeType == ClipboardFormats.Jpeg ? "image.jpg" : "image.png";
        var sent = await Task.Run(async () =>
            ResolveProjectId(client, remote) is { } id
                ? await client.UploadFileAsync(id, picture.Bytes, name, picture.MimeType, ct)
                : GitLabResult<GlUpload>.Fail(GitLabFailureKind.NotFound, "Project not found"), ct);
        if (!sent.Ok)
            throw new IOException(sent.Failure switch
            {
                { Status: 413 } => $"it is larger than {remote.Host} allows",
                { Kind: GitLabFailureKind.RateLimited } => $"{remote.Host} takes no more uploads for now",
                var other => other!.UserMessage(remote.Host),
            });
        var url = sent.Value.Url!;
        if (ResolveMarkdownUrl(url, remote) is { } shown) KeepPicture(shown, picture.Bytes);
        return new RichImage(url, sent.Value.Alt ?? "image");
    }
}
