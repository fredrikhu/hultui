<#
.SYNOPSIS
The native tray reference: a Windows Forms app with an icon in the notification area and the system's own popup
menu. No HultUI. docs/plans/24-reader-vm.md, section 7.10.

.DESCRIPTION
The same window, icon and menu as guest\tray-app: closing the window hides it, and the icon's click and "Open
window" bring it back. The menu is a ContextMenu (an HMENU, shown with TrackPopupMenuEx), not a ContextMenuStrip,
which Windows Forms draws itself.
#>
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$form = New-Object System.Windows.Forms.Form -Property @{ Text = 'Tray reference'; Width = 700; Height = 400; StartPosition = 'CenterScreen' }
$y = 30
foreach ($t in 'Fetch now', 'Settings') {
    $form.Controls.Add((New-Object System.Windows.Forms.Button -Property @{ Text = $t; Left = 30; Top = $y; Width = 120; Height = 36 }))
    $y += 56
}
$show = { $form.Show(); $form.Activate() }
$form.Add_FormClosing({ param($s, $e) $e.Cancel = $true; $form.Hide() })

$menu = New-Object System.Windows.Forms.ContextMenu
$open = $menu.MenuItems.Add('Open window'); $open.Add_Click($show)
$menu.MenuItems.Add('Nothing to send').Enabled = $false
$menu.MenuItems.Add('Sound && light').Checked = $true
[void]$menu.MenuItems.Add('-')
$pause = $menu.MenuItems.Add('Pause')
foreach ($t in 'One hour', 'All day') { [void]$pause.MenuItems.Add($t) }
[void]$menu.MenuItems.Add('-')
$menu.MenuItems.Add('Quit').Add_Click({ $icon.Dispose(); [System.Windows.Forms.Application]::ExitThread() })

$icon = New-Object System.Windows.Forms.NotifyIcon -Property @{
    Icon = [System.Drawing.SystemIcons]::Information; Text = 'Tray reference, 3 changes'; ContextMenu = $menu; Visible = $true }
$icon.Add_MouseClick({ param($s, $e) if ($e.Button -eq 'Left') { & $show } })
$form.Show()
[System.Windows.Forms.Application]::Run((New-Object System.Windows.Forms.ApplicationContext))
