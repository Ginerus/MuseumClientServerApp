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
using MuseumClient.ViewModels;

namespace MuseumClient.Views
{
    /// <summary>
    /// Логика взаимодействия для ExhibitsView.xaml
    /// </summary>
    public partial class ExhibitsView : UserControl
    {
        // Ширина карточки вместе с отступами (Width 180 + Margin 8 с каждой стороны)
        private const double CardSlot = 196;

        private ExhibitsViewModel? _vm;
        private double _savedOffset;

        public ExhibitsView()
        {
            InitializeComponent();

            // На случай, если размер известен раньше, чем появился DataContext
            Loaded += (_, _) => UpdateColumns(ExhibitList.ActualWidth);

            DataContextChanged += (_, e) =>
            {
                if (_vm != null)
                {
                    _vm.RowsRebuilding -= SaveScroll;
                    _vm.RowsRebuilt -= RestoreScroll;
                }

                _vm = e.NewValue as ExhibitsViewModel;

                if (_vm != null)
                {
                    _vm.RowsRebuilding += SaveScroll;
                    _vm.RowsRebuilt += RestoreScroll;
                }
            };
        }

        private ScrollViewer? FindScroller()
            => FindChild<ScrollViewer>(ExhibitList);

        private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var nested = FindChild<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }

        // После удаления или смены числа колонок возвращаем прежнюю позицию прокрутки
        private void SaveScroll() => _savedOffset = FindScroller()?.VerticalOffset ?? 0;

        private void RestoreScroll()
        {
            var offset = _savedOffset;
            Dispatcher.BeginInvoke(new Action(() => FindScroller()?.ScrollToVerticalOffset(offset)),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // Сколько карточек помещается в ряд — считаем по ширине списка
        private void List_SizeChanged(object sender, SizeChangedEventArgs e)
            => UpdateColumns(e.NewSize.Width);

        private void UpdateColumns(double width)
        {
            if (DataContext is not ExhibitsViewModel vm || width <= 0)
                return;

            double available = width - 24 - SystemParameters.VerticalScrollBarWidth;
            vm.SetColumns(Math.Max(1, (int)Math.Floor(available / CardSlot)));
        }

        // Миниатюру грузим только когда карточка реально появилась на экране
        private void Card_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe
                && fe.DataContext is MuseumClient.Models.ExhibitDto exhibit
                && DataContext is ExhibitsViewModel vm)
            {
                vm.RequestThumbnail(exhibit);
            }
        }
    }
}
