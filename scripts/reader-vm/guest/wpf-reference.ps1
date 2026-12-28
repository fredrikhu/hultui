<#
.SYNOPSIS
The WPF reference: a .NET Framework WPF window (Windows PowerShell 5.1), with WPF's own UI Automation
providers. docs/plans/24-reader-vm.md, section 7.2.

.DESCRIPTION
Windows Forms and plain Win32 edits reach UIA through its MSAA proxy, with no Text pattern; a WPF TextBox has
WPF's own provider with the Text pattern, as HultUI's TextInput has. So this one answers "what does a native
edit WITH the Text pattern say". It has:
- a Menu with IsMainMenu (F10 and Alt focus it), File, Edit, View, with no name, as step 10 (c) made
  HultUI's;
- "Name": a Label targeting an empty TextBox (also AutomationProperties.Name), focused at start;
- "Token": a Label targeting a PasswordBox, one Tab on.
#>
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="WPF Reference" Width="680" Height="260" WindowStartupLocation="CenterScreen">
  <DockPanel>
    <Menu DockPanel.Dock="Top" IsMainMenu="True">
      <MenuItem Header="_File"><MenuItem Header="_New"/><MenuItem Header="E_xit"/></MenuItem>
      <MenuItem Header="_Edit"><MenuItem Header="_Copy"/><MenuItem Header="_Paste"/></MenuItem>
      <MenuItem Header="_View"><MenuItem Header="_Refresh"/></MenuItem>
    </Menu>
    <Grid Margin="24">
      <Grid.ColumnDefinitions><ColumnDefinition Width="110"/><ColumnDefinition Width="360"/></Grid.ColumnDefinitions>
      <Grid.RowDefinitions><RowDefinition Height="40"/><RowDefinition Height="40"/></Grid.RowDefinitions>
      <Label Content="_Name" Target="{Binding ElementName=NameBox}"/>
      <TextBox x:Name="NameBox" Grid.Column="1" Margin="0,4" AutomationProperties.Name="Name"/>
      <Label Grid.Row="1" Content="_Token" Target="{Binding ElementName=TokenBox}"/>
      <PasswordBox x:Name="TokenBox" Grid.Row="1" Grid.Column="1" Margin="0,4" AutomationProperties.Name="Token"/>
    </Grid>
  </DockPanel>
</Window>
'@
$window = [Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($xaml))
$nameBox = $window.FindName('NameBox')
$window.Add_ContentRendered({ [void][Windows.Input.Keyboard]::Focus($nameBox) })
$null = $window.ShowDialog()
