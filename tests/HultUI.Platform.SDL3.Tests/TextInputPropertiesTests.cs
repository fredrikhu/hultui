using HultUI.Core.Platform;
using HultUI.Platform.SDL3;
using Xunit;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// What each <see cref="TextInputKind"/> asks of SDL (docs/design/SOFT-KEYBOARD.md §2): the type,
/// capitalization and correction that pick a phone's keyboard, and Android's own input type for
/// the kinds SDL has no type for. The numbers are <c>android.text.InputType</c>'s.
/// </summary>
public class TextInputPropertiesTests
{
    [Fact]
    public void Text_CapitalizesSentencesAndCorrects_WithNoAndroidOverride()
    {
        var p = SDL3Window.TextInputProperties(TextInputKind.Text);
        Assert.Equal(SDL.SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT, p.Type);
        Assert.Equal(SDL.SDL_Capitalization.SDL_CAPITALIZE_SENTENCES, p.Caps);
        Assert.True(p.Correct);
        Assert.Equal(0, p.Android);
    }

    [Fact]
    public void Password_IsSdlsHiddenPassword_NeverCorrected()
    {
        var p = SDL3Window.TextInputProperties(TextInputKind.Password);
        Assert.Equal(SDL.SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_PASSWORD_HIDDEN, p.Type);
        Assert.False(p.Correct);
        Assert.Equal(0, p.Android);
    }

    [Theory]
    [InlineData(TextInputKind.Number, 0x2)]              // CLASS_NUMBER
    [InlineData(TextInputKind.Decimal, 0x2 | 0x2000 | 0x1000)]   // with FLAG_DECIMAL and FLAG_SIGNED
    [InlineData(TextInputKind.Phone, 0x3)]               // CLASS_PHONE
    [InlineData(TextInputKind.Url, 0x1 | 0x10 | 0x80000)]        // TEXT, VARIATION_URI, NO_SUGGESTIONS
    public void TheKindsSdlHasNoTypeFor_CarryAndroidsInputType(TextInputKind kind, int inputType)
    {
        var p = SDL3Window.TextInputProperties(kind);
        Assert.Equal(inputType, p.Android);
        Assert.False(p.Correct);
    }

    [Theory]
    [InlineData(TextInputKind.Email, SDL.SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_EMAIL, SDL.SDL_Capitalization.SDL_CAPITALIZE_NONE, false)]
    [InlineData(TextInputKind.Username, SDL.SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_USERNAME, SDL.SDL_Capitalization.SDL_CAPITALIZE_NONE, false)]
    [InlineData(TextInputKind.Name, SDL.SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_NAME, SDL.SDL_Capitalization.SDL_CAPITALIZE_WORDS, false)]
    [InlineData(TextInputKind.Search, SDL.SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT, SDL.SDL_Capitalization.SDL_CAPITALIZE_NONE, true)]
    public void TheKindsSdlHasATypeFor_UseIt(TextInputKind kind, SDL.SDL_TextInputType type, SDL.SDL_Capitalization caps, bool correct)
    {
        var p = SDL3Window.TextInputProperties(kind);
        Assert.Equal(type, p.Type);
        Assert.Equal(caps, p.Caps);
        Assert.Equal(correct, p.Correct);
        Assert.Equal(0, p.Android);
    }

    [Theory]
    // As SDL's Android_ShowScreenKeyboard makes them, less AUTO_COMPLETE (0x10000): the emulator's
    // keyboard reported SDL's own as 0x1c001 for a one-line field and 0x2 for a number field.
    [InlineData(TextInputKind.Text, false, 0xc001)]      // CLASS_TEXT, CAP_SENTENCES, AUTO_CORRECT
    [InlineData(TextInputKind.Number, false, 0x2)]       // CLASS_NUMBER
    [InlineData(TextInputKind.Text, true, 0x2c001)]      // and MULTI_LINE
    [InlineData(TextInputKind.Email, false, 0x21)]       // EMAIL_ADDRESS
    [InlineData(TextInputKind.Name, false, 0x2061)]      // PERSON_NAME, CAP_WORDS
    [InlineData(TextInputKind.Password, false, 0x81)]    // PASSWORD
    [InlineData(TextInputKind.Username, false, 0x1)]
    [InlineData(TextInputKind.Search, false, 0x8001)]    // correction, no capitals
    [InlineData(TextInputKind.Url, true, 0x80011)]       // Android's own bits win, lines and all
    public void TheAndroidInputType_IsSdlsLessAutoComplete(TextInputKind kind, bool multiline, int expected)
    {
        // Given SDL as Android's own on every start, and handed to SDL's Java when focus moves
        // between kinds with the keyboard up, which SDL itself does not do.
        Assert.Equal(expected, SDL3Window.AndroidInputType(kind, multiline));
    }

    [Fact]
    public void NoKind_AsksForAutoComplete()
    {
        // TYPE_TEXT_FLAG_AUTO_COMPLETE: the app shows the completions, so the keyboard shows no
        // candidates. The likely reason SwiftKey offered no suggestions and took no swipe (SOFT-KEYBOARD.md §12).
        foreach (var kind in Enum.GetValues<TextInputKind>())
            foreach (bool multiline in new[] { false, true })
                Assert.Equal(0, SDL3Window.AndroidInputType(kind, multiline) & 0x10000);
    }

    [Fact]
    public void EveryKind_HasAnEntry_OtherThanTheTextFallback()
    {
        // A kind added to the enum and not to the table would fall through to Text's entry.
        var text = SDL3Window.TextInputProperties(TextInputKind.Text);
        foreach (var kind in Enum.GetValues<TextInputKind>())
            if (kind != TextInputKind.Text)
                Assert.NotEqual(text, SDL3Window.TextInputProperties(kind));
    }
}
