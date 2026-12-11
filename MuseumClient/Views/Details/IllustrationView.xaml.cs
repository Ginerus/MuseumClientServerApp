using MuseumClient.ViewModels.Details;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MuseumClient.Views.Details
{
    /// <summary>
    /// Просмотр изображения: масштаб колесом мыши к курсору, перетаскивание,
    /// двойной щелчок (вписать / 100%), полный экран по F, выход по Esc.
    /// </summary>
    public partial class IllustrationView : UserControl
    {
        private const double MaxScale = 20.0;

        private IllustrationViewModel? _vm;

        // Масштаб относительно «вписано в окно» (1 = вписано)
        private double _scale = 1.0;

        private bool _dragging;
        private Point _dragStart;
        private double _dragStartX, _dragStartY;

        // Состояние окна до входа в полный экран
        private Window? _fullscreenWindow;
        private WindowState _savedState;
        private WindowStyle _savedStyle;
        private ResizeMode _savedResize;
        private bool _savedTopmost;

        public IllustrationView()
        {
            InitializeComponent();

            DataContextChanged += OnDataContextChanged;
            Loaded += (_, _) => Focus();
            Unloaded += (_, _) => LeaveFullscreen();
        }

        // ---------- ViewModel ----------

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_vm != null)
                _vm.PropertyChanged -= OnVmPropertyChanged;

            _vm = e.NewValue as IllustrationViewModel;

            if (_vm != null)
                _vm.PropertyChanged += OnVmPropertyChanged;
        }

        private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IllustrationViewModel.IsCinemaMode))
            {
                if (_vm?.IsCinemaMode == true)
                    EnterFullscreen();
                else
                    LeaveFullscreen();
            }
            else if (e.PropertyName == nameof(IllustrationViewModel.Image))
            {
                ResetView(); // новая картинка — снова «по размеру»
            }
        }

        // ---------- Полный экран ----------

        private void EnterFullscreen()
        {
            if (_fullscreenWindow != null)
                return;

            var window = Window.GetWindow(this);
            if (window == null)
                return;

            _fullscreenWindow = window;
            _savedState = window.WindowState;
            _savedStyle = window.WindowStyle;
            _savedResize = window.ResizeMode;
            _savedTopmost = window.Topmost;

            // Сначала в обычное состояние, иначе окно без рамки не закроет панель задач
            window.WindowState = WindowState.Normal;
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.Topmost = true;
            window.WindowState = WindowState.Maximized;

            Focus();
        }

        private void LeaveFullscreen()
        {
            // Окно запоминаем при входе: после выгрузки контрола Window.GetWindow вернул бы null
            var window = _fullscreenWindow;
            _fullscreenWindow = null;

            if (_vm != null && _vm.IsCinemaMode)
                _vm.IsCinemaMode = false;

            if (window == null)
                return;

            window.Topmost = _savedTopmost;
            window.WindowStyle = _savedStyle;
            window.ResizeMode = _savedResize;
            window.WindowState = _savedState;
        }

        // ---------- Масштаб и перемещение ----------

        private double ViewW => Viewport.ActualWidth;
        private double ViewH => Viewport.ActualHeight;

        /// <summary>Масштаб, при котором одному пикселю картинки соответствует один пиксель экрана.</summary>
        private double ActualSizeScale()
        {
            var img = _vm?.Image;
            if (img == null || ViewW <= 0 || ViewH <= 0)
                return 1.0;

            // Размер картинки на экране в режиме «вписано»
            double fit = Math.Min(ViewW / img.Width, ViewH / img.Height);
            if (fit <= 0)
                return 1.0;

            return Math.Max(1.0 / fit, 1.0);
        }

        private void SetScale(double newScale, Point anchor)
        {
            newScale = Math.Clamp(newScale, 1.0, Math.Max(MaxScale, ActualSizeScale()));

            // Точка под курсором остаётся на месте: t' = c - (c - t) * s'/s
            double k = newScale / _scale;
            Move.X = anchor.X - (anchor.X - Move.X) * k;
            Move.Y = anchor.Y - (anchor.Y - Move.Y) * k;

            _scale = newScale;
            Scale.ScaleX = _scale;
            Scale.ScaleY = _scale;

            ClampMove();
            UpdateUi();
        }

        // Не даём утащить картинку за пределы области
        private void ClampMove()
        {
            double minX = ViewW - ViewW * _scale;
            double minY = ViewH - ViewH * _scale;

            Move.X = Math.Clamp(Move.X, Math.Min(minX, 0), 0);
            Move.Y = Math.Clamp(Move.Y, Math.Min(minY, 0), 0);
        }

        private void ResetView()
        {
            _scale = 1.0;
            Scale.ScaleX = 1.0;
            Scale.ScaleY = 1.0;
            Move.X = 0;
            Move.Y = 0;
            UpdateUi();
        }

        private Point Center => new(ViewW / 2, ViewH / 2);

        private void UpdateUi()
        {
            // Проценты считаем от реального размера, как в обычных просмотрщиках
            var img = _vm?.Image;
            if (img != null && ViewW > 0 && ViewH > 0)
            {
                double fit = Math.Min(ViewW / img.Width, ViewH / img.Height);
                ZoomText.Text = $"{Math.Round(fit * _scale * 100)}%";
            }
            else
            {
                ZoomText.Text = "100%";
            }

            Viewport.Cursor = _dragging ? Cursors.SizeAll
                            : _scale > 1.0001 ? Cursors.Hand
                            : Cursors.Arrow;
        }

        private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ClampMove();
            UpdateUi();
        }

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = Math.Pow(1.0015, e.Delta); // плавно и для тачпада, и для колеса
            SetScale(_scale * factor, e.GetPosition(Viewport));
            e.Handled = true;
        }

        private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            Focus();

            if (e.ClickCount == 2)
            {
                // Двойной щелчок: вписать <-> реальный размер в точке щелчка
                if (_scale > 1.0001)
                    ResetView();
                else
                    SetScale(ActualSizeScale() > 1.01 ? ActualSizeScale() : 2.0, e.GetPosition(Viewport));
                return;
            }

            if (_scale <= 1.0001)
                return;

            _dragging = true;
            _dragStart = e.GetPosition(Viewport);
            _dragStartX = Move.X;
            _dragStartY = Move.Y;
            Viewport.CaptureMouse();
            UpdateUi();
        }

        private void Viewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging)
                return;

            var p = e.GetPosition(Viewport);
            Move.X = _dragStartX + (p.X - _dragStart.X);
            Move.Y = _dragStartY + (p.Y - _dragStart.Y);
            ClampMove();
        }

        private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragging)
                Viewport.ReleaseMouseCapture();
        }

        private void Viewport_LostMouseCapture(object sender, MouseEventArgs e)
        {
            _dragging = false;
            UpdateUi();
        }

        // ---------- Кнопки панели ----------

        private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetScale(_scale * 1.25, Center);
        private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetScale(_scale / 1.25, Center);
        private void Fit_Click(object sender, RoutedEventArgs e) => ResetView();
        private void ActualSize_Click(object sender, RoutedEventArgs e) => SetScale(ActualSizeScale(), Center);

        // ---------- Клавиатура ----------

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            switch (e.Key)
            {
                case Key.Escape:
                    if (_vm?.IsCinemaMode == true)
                    {
                        _vm.IsCinemaMode = false;
                        e.Handled = true;
                    }
                    break;

                case Key.F:
                case Key.F11:
                    if (_vm != null)
                    {
                        _vm.IsCinemaMode = !_vm.IsCinemaMode;
                        e.Handled = true;
                    }
                    break;

                case Key.Add:
                case Key.OemPlus:
                    SetScale(_scale * 1.25, Center);
                    e.Handled = true;
                    break;

                case Key.Subtract:
                case Key.OemMinus:
                    SetScale(_scale / 1.25, Center);
                    e.Handled = true;
                    break;

                case Key.D0:
                case Key.NumPad0:
                    ResetView();
                    e.Handled = true;
                    break;

                case Key.D1:
                case Key.NumPad1:
                    SetScale(ActualSizeScale(), Center);
                    e.Handled = true;
                    break;
            }
        }
    }
}
