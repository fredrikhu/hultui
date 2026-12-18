<#
.SYNOPSIS
The native reference: a Windows Forms form (Windows PowerShell 5.1, .NET Framework) with the native controls
that round 22's Narrator failures compare against. No HultUI. docs/plans/24-reader-vm.md, section 7.2.

.DESCRIPTION
- A MainMenu: a real Win32 menu bar (HMENU), with File, Edit and View.
- "Name": an empty single-line TextBox (a Win32 EDIT), named by the Label before it, as a dialog's static
  text names the edit after it. It has the focus when the form opens (labels take no Tab stop).
- "Token": a TextBox with UseSystemPasswordChar (ES_PASSWORD, the system's mask character), one Tab on.
The harness starts it with powershell.exe -STA -File, with no console window (Start-GuestApp).
#>
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$form = New-Object System.Windows.Forms.Form
$form.Text = 'Native Reference'
$form.ClientSize = New-Object System.Drawing.Size(640, 240)
$form.StartPosition = 'CenterScreen'
$form.Font = New-Object System.Drawing.Font('Segoe UI', 10)

$menu = New-Object System.Windows.Forms.MainMenu
foreach ($m in @(@('&File', @('&New', 'E&xit')), @('&Edit', @('&Copy', '&Paste')), @('&View', @('&Refresh')))) {
    $top = New-Object System.Windows.Forms.MenuItem($m[0])
    foreach ($s in $m[1]) { [void]$top.MenuItems.Add($s) }
    [void]$menu.MenuItems.Add($top)
}
$form.Menu = $menu

function Add-Field([string]$label, [int]$y, [int]$tab, [bool]$password) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text = $label; $l.AutoSize = $true
    $l.Location = New-Object System.Drawing.Point(24, ($y + 4)); $l.TabIndex = $tab
    $t = New-Object System.Windows.Forms.TextBox
    $t.Location = New-Object System.Drawing.Point(140, $y); $t.Width = 360; $t.TabIndex = $tab + 1
    if ($password) { $t.UseSystemPasswordChar = $true }
    $form.Controls.Add($l); $form.Controls.Add($t)
    $t
}
$name = Add-Field 'Name' 32 0 $false
$null = Add-Field 'Token' 80 2 $true
$form.Add_Shown({ $name.Focus() })
[System.Windows.Forms.Application]::Run($form)
