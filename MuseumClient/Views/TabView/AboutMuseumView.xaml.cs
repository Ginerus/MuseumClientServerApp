using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace MuseumClient.Views
{
    /// <summary>
    /// Логика взаимодействия для AboutMuseumView.xaml
    /// </summary>
    public partial class AboutMuseumView : UserControl
    {
        public AboutMuseumView()
        {
            InitializeComponent();
        }

        // При входе в режим редактирования сразу ставим курсор в конец текста
        private void DescriptionEditor_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true && sender is TextBox box)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    box.Focus();
                    box.CaretIndex = box.Text.Length;
                }), System.Windows.Threading.DispatcherPriority.Input);
            }
        }
    }
}
