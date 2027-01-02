# Versions and stability

What you can count on when you build an app or a library on HultUI, from version 0.2.0 on. The previews before it
(`0.1.0-preview.N`) promised nothing.

| A release like | May break your app | What is in it |
|---|---|---|
| **0.2.1**, after 0.2.0 (a patch) | No | Fixes, and new things beside the old |
| **0.3.0**, after any 0.2 (a minor version) | Yes, and the changelog says how | Anything |
| **0.3.0-preview.1** (a preview) | Yes | What the next version may become, to try |

**In a project file**, ask for the newest patch of the version you built on:

```xml
<PackageReference Include="HultUI" Version="0.2.*" />
```

Every HultUI package has the same version, except those that only carry a native library (`HultUI.Media.Mpv.Natives`,
`HultUI.WebView.Cef.Natives.*`). Use them at the same one.

## A patch never breaks an app

Code that compiled against 0.2.0 compiles against every 0.2.x, and a library built on 0.2.0 runs in an app that has
a later 0.2.x. In a patch:

- no public type, member or parameter is removed, renamed or changed
- nothing is added that your code has to implement, such as a member of an interface
- your code gets no new warnings: no old name is marked obsolete, and no new rule is added to the analyzers
- HultUI asks for the same .NET and the same Godot, Android and Windows versions as before

A patch does change what was wrong. If a control is drawn, measured or announced wrongly, and that is fixed, your app
shows the difference. The [changelog](../CHANGELOG.md) lists it as "Fixed".

## A minor version says what it breaks

- **Every break is in the changelog**, marked "Breaking", with what to do instead.
- **The old name stays for one minor version where it can.** It works as before, and the compiler tells you what to use
  instead. What is marked obsolete in 0.3.0 is there in every 0.3.x, and may be gone in 0.4.0. Some changes cannot be
  made that way, and then only the changelog tells you.

Fixes go into the newest minor version only.

## What the promise covers

The public API of every `HultUI` package: types, members, the names of parameters, and which interfaces and base types a
type has.

**Not covered:**

- **How things look.** A new minor version may change a control's colours, sizes and spacing, or a theme's. The changelog
  says so.
- **`HultUI.Terminal.XTermNet`.** It is another project's terminal emulator, packed for `HultUI.Terminal`. Use
  `HultUI.Terminal`.
- **What is meant for people to read**: log lines, the text of exceptions, the inspector, `DumpAccessibilityTree()`.
- **The `HULTUI_*` [environment variables](ENVIRONMENT.md)** and the defines for building HultUI itself.

**New names can clash with yours.** If your app has an extension method with the same name as a new one of HultUI's, the
compiler may ask you to choose. That can happen in a patch. No .NET library can rule it out.

## How it is checked

Every change to HultUI is compared with the last release on nuget.org before it is merged, package by package, with
Microsoft's [ApiCompat](https://learn.microsoft.com/dotnet/fundamentals/apicompat/overview). A break that nobody meant to
make fails the build. A break that is meant is listed in
[`src/api-breaks.txt`](https://github.com/fredrikhu/hultui/blob/main/src/api-breaks.txt), and a patch release that has
one cannot be published.

The comparison sees the API, not what it does. If a patch changes something you relied on and the changelog does not
explain it, [open an issue](https://github.com/fredrikhu/hultui/issues): that is a fault.

## When 1.0 comes

There is no date. In 1.0 the promise gets longer: nothing breaks until 2.0.
