using System.Windows.Controls;
using Vending.Kiosk.Animations;

namespace Vending.Kiosk.Views;

public partial class CatalogView : UserControl
{
    public CatalogView()
    {
        InitializeComponent();
        // The cart icon is where added products fly to.
        Loaded += (_, _) => CartAnimator.Target = CartIcon;
        Unloaded += (_, _) =>
        {
            if (ReferenceEquals(CartAnimator.Target, CartIcon)) CartAnimator.Target = null;
        };
    }
}
