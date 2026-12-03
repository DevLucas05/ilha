using System.Windows;

namespace Ilha;

public partial class IslandWindow : Window
{
    public IslandWindow()
    {
        InitializeComponent();
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
    }
}
