namespace HultUI.Core.RichText;

/// <summary>
/// A picture's file as it was on the clipboard: what an app stores or uploads, to answer with the
/// <see cref="RichImage"/> a document can hold (<see cref="Elements.RichTextEditorElement.ImagePasted"/>).
/// </summary>
/// <param name="Bytes">The whole file.</param>
/// <param name="MimeType">What kind of file: <c>image/png</c>, or <c>image/jpeg</c> where that is all there is.</param>
public sealed record RichImageData(byte[] Bytes, string MimeType);
