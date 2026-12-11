using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace MuseumClient.ViewModels.Details
{
    public class IllustrationViewModel : INotifyPropertyChanged
    {
        private readonly ApiService _apiService;
        private readonly int _id;

        // Исходные байты: берём из них и картинку, и файл для скачивания (второй запрос не нужен)
        private byte[]? _bytes;

        public string Title { get; private set; } = "";
        public string Description { get; private set; } = "";
        public string DepartmentName { get; private set; } = "";

        private BitmapImage? _image;
        public BitmapImage? Image
        {
            get => _image;
            private set { _image = value; OnPropertyChanged(nameof(Image)); }
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set { _isLoading = value; OnPropertyChanged(nameof(IsLoading)); }
        }

        private string _errorText = "";
        public string ErrorText
        {
            get => _errorText;
            private set
            {
                _errorText = value;
                OnPropertyChanged(nameof(ErrorText));
                OnPropertyChanged(nameof(HasError));
            }
        }
        public bool HasError => !string.IsNullOrEmpty(_errorText);

        /// <summary>
        /// Режим «во весь экран»: окно разворачивается, прячутся шапка, описание и боковое меню.
        /// Сами окно и меню переключает IllustrationView / ContentHubView по этому флагу.
        /// По умолчанию выключен (раньше флаг назывался IsFullscreen и по умолчанию был true).
        /// </summary>
        private bool _isCinemaMode;
        public bool IsCinemaMode
        {
            get => _isCinemaMode;
            set
            {
                if (_isCinemaMode == value) return;
                _isCinemaMode = value;
                OnPropertyChanged(nameof(IsCinemaMode));
            }
        }

        public RelayCommand DownloadCommand { get; }
        public RelayCommand ToggleCinemaCommand { get; }
        public RelayCommand RetryCommand { get; }

        public IllustrationViewModel(int id)
        {
            _id = id;

            var config = new ConfigService().Server;
            _apiService = new ApiService(config, AuthService.Instance());

            DownloadCommand = new RelayCommand(async _ => await DownloadAsync(), _ => _bytes != null);
            ToggleCinemaCommand = new RelayCommand(_ => { IsCinemaMode = !IsCinemaMode; return Task.CompletedTask; });
            RetryCommand = new RelayCommand(async _ => await LoadIllustrationAsync());

            _ = LoadIllustrationAsync();
        }

        public async Task LoadIllustrationAsync()
        {
            try
            {
                IsLoading = true;
                ErrorText = "";

                var response = await _apiService.GetAsync<MediaFileSingleResponse>($"MediaFile/{_id}");

                if (response?.Data != null)
                {
                    Title = response.Data.Title;
                    Description = response.Data.Description;
                    DepartmentName = response.Data.Department?.Name ?? "";

                    OnPropertyChanged(nameof(Title));
                    OnPropertyChanged(nameof(Description));
                    OnPropertyChanged(nameof(DepartmentName));
                }

                var bytesTask = _apiService.GetBytesAsync($"MediaFile/stream/{_id}");

                if (await Task.WhenAny(bytesTask, Task.Delay(30000)) != bytesTask)
                    throw new TimeoutException("Превышено время загрузки изображения.");

                var bytes = await bytesTask;

                // Декодирование большого снимка не должно подвешивать интерфейс
                var image = await Task.Run(() =>
                {
                    var bmp = new BitmapImage();
                    using var ms = new MemoryStream(bytes);
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                });

                _bytes = bytes;
                Image = image;
                DownloadCommand.RaiseCanExecuteChanged();
            }
            catch (Exception ex)
            {
                ErrorText = ex is TimeoutException
                    ? ex.Message
                    : "Не удалось загрузить изображение. Проверьте подключение к серверу.";
            }
            finally
            {
                IsLoading = false;
            }
        }

        private async Task DownloadAsync()
        {
            if (_bytes == null) return;

            try
            {
                var ext = DetectExtension(_bytes);

                var dialog = new SaveFileDialog
                {
                    FileName = MakeSafeFileName($"{Title}_{_id}"),
                    Filter = "Изображение (*" + ext + ")|*" + ext + "|Все файлы (*.*)|*.*",
                    DefaultExt = ext,
                    AddExtension = true
                };

                if (dialog.ShowDialog() == true)
                {
                    await File.WriteAllBytesAsync(dialog.FileName, _bytes);
                    InfoService.Show("Изображение сохранено.");
                }
            }
            catch (Exception ex)
            {
                InfoService.Show("Не удалось сохранить файл: " + ex.Message);
            }
        }

        // Расширение определяем по содержимому, а не угадываем jpg
        private static string DetectExtension(byte[] b)
        {
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
            if (b.Length > 4 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
            if (b.Length > 3 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return ".gif";
            if (b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[8] == 'W' && b[9] == 'E') return ".webp";
            if (b.Length > 2 && b[0] == 'B' && b[1] == 'M') return ".bmp";
            return ".jpg";
        }

        private static string MakeSafeFileName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
