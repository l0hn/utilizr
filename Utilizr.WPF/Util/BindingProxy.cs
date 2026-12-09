using System.Windows;

namespace Utilizr.WPF.Util
{
    /// <summary>
    /// Ability to bind the Data property to something of your choosing, while
    /// have this declared as a resource. Super user for scenarios where the 
    /// visual tree differs, such as popups, context menus, etc.
    /// </summary>
    public class BindingProxy : Freezable
    {
        public static readonly DependencyProperty DataProperty =
            DependencyProperty.Register(
                nameof(Data),
                typeof(object),
                typeof(BindingProxy),
                new PropertyMetadata(null)
            );

        public object? Data
        {
            get { return GetValue(DataProperty); }
            set { SetValue(DataProperty, value); }
        }

        protected override Freezable CreateInstanceCore()
        {
            return new BindingProxy();
        }
    }
}