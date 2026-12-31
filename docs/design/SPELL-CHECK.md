# Spell-check in text fields — design

**Status (2026-12-31): proposed, not built. §10 is the one question that needs an answer: whether to build it.**

A field where people write prose should underline misspelled words and offer corrections in its menu. In our apps
that is above all Junction's commit messages and merge request descriptions. This note says how, and what was tried.

**In short:**

- **The system's own spell-checker does the checking:** Windows' built-in one, and Enchant on Linux. We ship no dictionaries and send
  no text anywhere, and a word added in another app is known here too.
- **HultUI decides which words to ask about.** Commit messages are full of names, paths and code. Asked about every word, Windows marks something
  in 74 % of 3,000 of this repository's messages. With the rule in §3.3, British beside American English, and the repository's own names, it is 19 %, and 1 % of
  the first lines.
- **It is off until an app turns it on for a field,** with one call. Of the 51 text fields in our apps about 8 hold prose.
- **The parts most likely to go wrong were tried** in a throwaway build (§7), and they work.
- **Recommended: build it.**

## 1. What exists

- `TextInput`, `TextArea` and `RichTextEditor` have undo, word boundaries and a context menu, which are what a correction needs. There is
  no spell-check, and no place to plug one in.
- `TextSpan.Decoration` can underline a piece of text, but only straight or dotted, and in the text's own colour.
- `Element.Language` can say what language a field's content is in (docs/LOCALIZATION.md).
- Plain fields tell a screen reader their text, but nothing about how parts of it are marked. The rich text editor does tell its formatting.
- Web pages in `WebView` are not part of this. The browser engine has its own checker.

The fields that hold prose:

| App | Field | Element |
|---|---|---|
| Junction | Commit summary, merge request title | `TextInput` |
| Junction | Commit description, new message in a rebase | `TextArea` |
| Junction | Merge request description, review comment, reply | `RichTextEditor` |
| Aperture | Problem report, reply to a report | `TextArea` |

The other fields are searches, paths, branch names, addresses, passwords and code.

## 2. What others do

| | Checker | On by itself? |
|---|---|---|
| [WPF](https://learn.microsoft.com/dotnet/api/system.windows.controls.spellcheck) | its own | no |
| [UWP and WinUI](https://learn.microsoft.com/en-us/UWP/api/windows.ui.xaml.controls.textbox.isspellcheckenabled) | Windows' | yes |
| [Flutter](https://api.flutter.dev/flutter/services/DefaultSpellCheckService-class.html) | the phone's; Android and iOS only | no |
| Avalonia | none; packages by others | |
| [Chromium](https://chromium.googlesource.com/chromium/src/+/ca82da4b11/components/spellcheck/browser/windows_spell_checker.cc) | Windows' on Windows, its own elsewhere | yes |
| [Visual Studio](https://learn.microsoft.com/en-us/visualstudio/ide/text-spell-checker) | a dictionary per language, with rules for code | a button turns it on and off |

Two things worth taking over: Chromium marks a word only when it is wrong in **every** language the user has, and Visual Studio passes
over pieces of three letters or fewer.

## 3. The design

### 3.1 The system's checker

| System | Checker | Where the dictionaries come from |
|---|---|---|
| Windows | [`ISpellChecker`](https://learn.microsoft.com/en-us/windows/win32/api/spellcheck/nn-spellcheck-ispellchecker), part of Windows since 8 | [the languages added in Windows' settings](https://learn.microsoft.com/windows-hardware/manufacture/desktop/features-on-demand-language-fod) |
| Linux | [Enchant](https://github.com/rrthomas/enchant), loaded if it is there | the distribution's packages |
| Android | none in the first version | |

- **No checker, or no dictionary for the language: no marks and no error.** Our RPMs that use it recommend `enchant2`.
- **A language the system lacks stays unchecked.** The Windows 11 PC this was tried on had English and nothing else. Swedish appears when it is
  added in Windows' language settings.
- **Android** can wait, because the phone's keyboard already corrects ordinary text fields.
- **Shipping our own** was considered: [WeCantSpell.Hunspell](https://www.nuget.org/packages/WeCantSpell.Hunspell) is managed code and
  reads the usual dictionaries. But each dictionary has its own licence and size (the Swedish one is 2.3 MB), and the user's own words would not be shared with
  other apps. It fits behind the same interface, so it can become a package of its own if someone needs it.

### 3.2 The interface in Core

```csharp
/// Always called on one worker thread.
public interface ISpellChecker
{
    IReadOnlyList<string> Languages { get; }          // the user's that have a dictionary
    bool IsRight(string word, string language);
    IReadOnlyList<string> Suggest(string word, string language);
    void Learn(string word, string language);         // the user's dictionary, on disk
}
```

`Application.SpellChecker` holds it, and is the system's unless the app gives another. A headless session has none unless the test
gives one, so no test and no count in the performance gate depends on the machine's dictionaries. A small fake with a list of words comes with it, as
`InMemoryCredentialStore` does for credentials.

Answers are kept per word. A field asks, draws what is known, and is drawn again when the rest has been answered. Typing never waits.

### 3.3 Which words are checked

Text between spaces is looked at as a whole first:

- **Skipped as a name or code:** anything with a digit or one of `_ / \ @ # < > = | ~ $ % ^ & +` in it, `Foo.Bar`, `a:b`, `--flag`,
  `Call()`, and everything between backticks. In the rich text editor also code blocks and inline code.
- **Skipped as a name:** a word with a capital after its first letter, such as HultUI or NVDA.
- **Skipped as too short:** one and two letters.
- A final `'s` is left out of the question, so "Skia's" is right when "Skia" is.
- **Skipped when the app says so.** Junction gives the words of the open repository's file names, so "Skia" and "swapchain" pass in ours.

The same rule runs on every system. Windows can be given a whole sentence instead, but then it marks parts of paths ("src", "Foo.cs"), and Enchant only takes words.

What the rule does to the latest 3,000 commit messages on main, with American and British English:

| Messages without a single mark | Linux | Windows |
|---|---|---|
| Every word asked about (American only) | 20 % | 26 % |
| With the rule | 42 % | 65 % |
| With the rule and the repository's words | 62 % | **81 %** |
| First lines, with the rule | 82 % | 94 % |
| First lines, with the rule and the repository's words | 96 % | **99 %** |

What is left is mostly jargon: "autoscroll", "Mcycles", "unpaced". One click on "Add to dictionary" settles each.
These messages are long, on average 145 checked words.

### 3.4 Which language

- **The field's own `Language`, if it has one,** and nothing else.
- **Otherwise the user's languages:** those in the system's list (on Linux, the locale's), and the one the system is shown in. A word is right when it is right in any of them.
  Little is lost by that: of 20,000 random one-letter slips, 94.9 % are caught with English, 92.5 % with English and Swedish, and 92.0 % with German added.
- **A region without a dictionary of its own takes the language's main ones.** For English in a country it has no dictionary for, Windows says yes
  and hands out the American checker, which marks "colour". The checker's own language tag tells us, and then British counts too.
- **A paragraph in a language we have no dictionary for is left alone.** It is taken to be one when it has at least four words to check and more
  than half are wrong. Without this, a Swedish message on a PC with only English is all marks. Measured on lines from git's Swedish translation and
  on our own messages: it recognises 91.5 % of the Swedish lines of that length, and wrongly passes over 3 of 45,084 English ones.
  Shorter Swedish lines still get marks.
- **Chinese, Japanese and Thai are not checked,** as they put no spaces between words.

### 3.5 The marks

- **A wavy line in the theme's error colour,** drawn over the text. It moves nothing, so it costs no layout.
- **Worked out from the text, never stored with it.** There is nothing to move along when text is inserted, undone or replaced. Only lines on screen are checked, and the
  result is kept per line until that line changes.
- **Not under the word being typed.** The mark comes when the caret leaves the word.
- **Never** in password fields, read-only fields, or a field whose `TextInputKind` is something other than ordinary text.

### 3.6 The menu

On a marked word the menu starts with up to five suggestions, then "Add to dictionary" and "Ignore", then the usual items.

- **A right-click moves the caret to the word,** unless it is inside the selection. The rich text editor does that today, and `TextInput` and `TextArea`
  will do it too. The Menu key and Shift+F10 open the same menu for the word at the caret.
- **Correcting is one undo step.**
- **"Add to dictionary"** adds to the system's dictionary for that user, and other apps then know the word as well.
- **"Ignore"** lasts until the app closes and covers all its fields. HultUI keeps the list itself: Windows' own "ignore" reaches only the one checker
  it was said to, which was tried.
- **Suggestions are fetched when the menu opens,** on the worker, and the menu waits at most 150 ms for them. They took 1 to 6 ms on Windows and up to 82 ms for Swedish on Linux.
- The words of the menu are new members of `HultUIStrings`.

### 3.7 Screen readers

A mark that is only drawn is no help to someone who can't see it. Both readers' source was read for what they listen to:

- **NVDA** takes the UIA annotation type [`SpellingError`](https://learn.microsoft.com/en-ca/Windows/win32/winauto/uiauto-annotation-type-identifiers) on a stretch of text.
- **Orca** takes the AT-SPI text attribute `invalid=spelling`.

Plain fields get this too, which means they tell their first text attributes. None of it has been tried by ear.

## 4. What an app does

```csharp
TextArea.New(description).SpellCheck()

// Words that are right here, whatever a dictionary says. The set is the app's, and can change.
TextInput.New(summary).SpellCheck(repositoryWords)

// A field known to be in one language.
TextArea.New(answer).SpellCheck().Language("fr")
```

**Why it is off by default.** On by default, about 43 of our 51 fields would have to turn it off, and one that is forgotten puts marks under a
search or a branch name. A forgotten field the other way only lacks something.

## 5. Not part of it

- Grammar, repeated words, and correcting by itself while typing.
- Names inside code: `recieveBuffer` is not marked.
- A key that jumps to the next misspelled word (F7 in Office). It can be added later.
- A list where the user removes words they added. That is the system's.

## 6. The work

| Stage | What | Size (an estimate) |
|---|---|---|
| 1 | The interface, the word rule, the Windows and Linux checkers, languages | M |
| 2 | Marks and menu in `TextInput` and `TextArea`; Junction's commit message and title; Aperture's two fields | M |
| 3 | The same in `RichTextEditor`; Junction's descriptions and comments | S |
| 4 | Screen readers, heard in NVDA, Narrator and Orca | M |
| 5 | A setting in Junction to turn it off, docs, the RPMs' recommendation | S |

Each stage is a pull request of its own. After stage 2 it is useful in Junction.

**How it is tested.** The word rule and the marks with the fake checker, headless. The real checkers with a few words each on the Windows
and Linux build machines, skipped where there is no dictionary. The performance gate shows that a field without it costs what it did.

## 7. What was tried

A throwaway build on Linux, with Enchant, in Junction's commit message and the rich text editor of the Fluent sample. It is not in the repository.
Windows' checker was tried by itself, in a small program on a Windows 11 PC.

| Question | Answer |
|---|---|
| Do marks, menu and correcting work? | Yes, in all three elements, by eye. The correction undoes in one step. In Junction the menu opens with the Menu key as well |
| Can Windows' checker be used without WPF or WinUI? | Yes, from an ordinary background thread, with the COM code the compiler generates, as our notifications have it |
| What does Windows' checker cost? | About 11 ms to start with one language, then 0.02 to 0.05 ms a word |
| What does Enchant cost? | Loading: 3 ms for English, 29 ms for German, 61 ms for Swedish. Then 0.02 ms a word at most. So it belongs on a worker |
| What does a typed key cost, with about 3,400 characters on screen? | `TextArea`: 0.55 → 0.63 ms and 15.5 → 21.6 KB. Rich text: 0.54 → 0.73 ms and 13.9 → 23.5 KB. That is with nothing kept per line, which the real build does |

**Not tried:** the whole of it on Windows (only the checker was), "Add to dictionary" on either system, a NativeAOT build, any screen reader, and the
rule for a paragraph in another language inside the build (it was measured on text files).

Two traps for whoever builds it:

- **Asking Windows for a checker can give another language than you asked for,** and `IsSupported` says yes all the same. Look at the checker's own tag.
- **Check a line of text whole, not row by row.** A path that wraps is otherwise two pieces, and the second no longer looks like a path.

## 8. What can go wrong

- **Marks that are mostly wrong get ignored, or turned off.** That is the real risk in a developer's tool, and why §3.3 was measured before anything else.
  The numbers are from one repository, written in careful English. Another team's messages can do worse.
- **The same text can look different on two machines.** The dictionaries are the system's, and on Linux two to three times as many words were marked as on Windows.
- **A missing dictionary is silent.** Someone who writes Swedish sees no marks and may take it that all is right. Junction's setting should say which
  languages are checked.

## 9. If it is not built

Nothing gets harder by waiting. It is an addition to three elements, and no API has to be kept free for it.

## 10. The question

**Build it, keep the design, or drop it?**

- **Build it (recommended).** It is useful in Junction from stage 2, the parts most likely to go wrong have been tried, and other apps built on
  HultUI get it with one call. Stages 1 to 5, each its own pull request.
- **Keep the design.** Right if other work matters more now. The document stays, and nothing is lost by waiting.
- **Drop it.** Right if marks in commit messages would annoy you more than they help. `docs/DECISIONS.md` then says declined.

The two choices in §3 worth a second look before stage 1 are the system's checker rather than our own (§3.1), and off by default (§4).
