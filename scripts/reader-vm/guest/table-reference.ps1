<#
.SYNOPSIS
The native tables: what Windows' own tables tell a reader of their rows, columns and cells. No HultUI.
docs/plans/24-reader-vm.md, section 7.6.

.DESCRIPTION
WinUI has no table among Windows' own controls. The Community Toolkit's DataGrid comes from Silverlight's, and so
has WPF's design. So:
- list (the default): a WPF ListView with a GridView: the keyboard moves by row, as in HultUI's TableView;
- grid: a WPF DataGrid, read only, whose rows are selected whole: the keyboard moves by cell;
- files: the common Open dialog in its details view, which is Explorer's list: the keyboard moves by row.
The first two hold the same six files, sorted by name, between a "Before" button, focused at start, and an "After"
one. The dialog shows C:\fixtures\repos\delta, with the focus in its file name.
#>
param([ValidateSet('list', 'grid', 'files')][string]$Kind = 'list')

if ($Kind -eq 'files') {
    Add-Type -AssemblyName System.Windows.Forms
    # The dialog's owner is this process's main window, which the harness waits for and brings to the front.
    $owner = New-Object System.Windows.Forms.Form -Property @{ Text = 'Files Reference'; Width = 1100; Height = 700; StartPosition = 'CenterScreen' }
    $owner.Add_Shown({
        $dialog = New-Object System.Windows.Forms.OpenFileDialog -Property @{ InitialDirectory = 'C:\fixtures\repos\delta'; Title = 'Files Reference' }
        [void]$dialog.ShowDialog($owner)
    })
    [void]$owner.ShowDialog()
    return
}

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$columns = 'Name', 'Size', 'Kind', 'Changed'
$table = if ($Kind -eq 'list') {
    $cells = ($columns | ForEach-Object { "<GridViewColumn Header=`"$_`" Width=`"140`" DisplayMemberBinding=`"{Binding $_}`"/>" }) -join "`n"
    "<ListView x:Name=`"Table`" AutomationProperties.Name=`"Files`" SelectionMode=`"Single`" Height=`"260`"><ListView.View><GridView>$cells</GridView></ListView.View></ListView>"
}
else {
    $cells = ($columns | ForEach-Object { "<DataGridTextColumn Header=`"$_`" Width=`"140`" Binding=`"{Binding $_}`"/>" }) -join "`n"
    "<DataGrid x:Name=`"Table`" AutomationProperties.Name=`"Files`" SelectionMode=`"Single`" SelectionUnit=`"FullRow`" IsReadOnly=`"True`" AutoGenerateColumns=`"False`" Height=`"260`"><DataGrid.Columns>$cells</DataGrid.Columns></DataGrid>"
}
[xml]$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Table Reference" Width="680" Height="420" WindowStartupLocation="CenterScreen">
  <StackPanel Margin="24">
    <Button x:Name="Before" Content="Before" Width="120" HorizontalAlignment="Left"/>
    $table
    <Button x:Name="After" Content="After" Width="120" HorizontalAlignment="Left"/>
  </StackPanel>
</Window>
"@
$window = [Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($xaml))
$list = $window.FindName('Table')
$rows = @(
    @('alpha.txt', '12 KB', 'Text', 'Monday'), @('beta.md', '4 KB', 'Markdown', 'Tuesday'), @('delta.png', '310 KB', 'Picture', 'Friday'),
    @('gamma.txt', '7 KB', 'Text', 'Sunday'), @('omega.zip', '2 MB', 'Archive', 'Monday'), @('sigma.md', '9 KB', 'Markdown', 'Thursday')
) | ForEach-Object { [pscustomobject]@{ Name = $_[0]; Size = $_[1]; Kind = $_[2]; Changed = $_[3] } }
# A row's name is its item's words; a view model of an app says its own, as this ToString does.
$rows | ForEach-Object { $_ | Add-Member -MemberType ScriptMethod -Name ToString -Value { $this.Name } -Force }
$list.ItemsSource = [object[]]$rows
$sorted = New-Object System.ComponentModel.SortDescription 'Name', 'Ascending'
$list.Items.SortDescriptions.Add($sorted)
if ($Kind -eq 'grid') { $list.Columns[0].SortDirection = 'Ascending' }
$before = $window.FindName('Before')
$window.Add_ContentRendered({ [void][Windows.Input.Keyboard]::Focus($before) })
$null = $window.ShowDialog()
