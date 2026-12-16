using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace DevEnvManager.Controls;

public partial class WaterBottle : UserControl
{
    public WaterBottle()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (Resources["WaterStoryboard"] is Storyboard storyboard)
            {
                storyboard.Begin(this, true);
            }
        };
    }
}
