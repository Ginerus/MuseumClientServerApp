using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace MuseumClient.ViewModels
{
    public class AboutMuseumViewModel : INotifyPropertyChanged
    {
        private string _departmentCount = "Загрузка...";
        private string _documentCount = "Загрузка...";
        private string _exhibitCount = "Загрузка...";
        private string _mediaFileCount = "Загрузка...";
        private string _museumDescription = "Загрузка...";

        // Описание успешно загружено с сервера (до этого редактировать нельзя,
        // иначе в базу можно сохранить «Загрузка...» или текст ошибки)
        private bool _isDescriptionLoaded;
        private bool _isLoading;

        private readonly ApiService _apiService;

        // Команды
        public RelayCommand LoadCommand { get; }
        public RelayCommand EditDescriptionCommand { get; }
        public RelayCommand SaveDescriptionCommand { get; }
        public RelayCommand CancelDescriptionCommand { get; }

        private bool _canEdit;
        public bool CanEdit
        {
            get => _canEdit;
            set
            {
                _canEdit = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanEdit)));
            }
        }

        public AboutMuseumViewModel()
        {
            // Получаем настройки сервера из ConfigService
            var config = new ConfigService().Server;

            // Создаём ApiService с токеном из AuthService
            _apiService = new ApiService(config, AuthService.Instance());

            // Команды
            LoadCommand = new RelayCommand(async _ => await LoadDepartmentCountAsync());
            EditDescriptionCommand = new RelayCommand(async _ => await StartEdit(),
                _ => _isDescriptionLoaded && !IsEditing && !IsSaving);
            SaveDescriptionCommand = new RelayCommand(async _ => await SaveDescription(),
                _ => IsEditing && !IsSaving);
            CancelDescriptionCommand = new RelayCommand(async _ => await CancelEdit(),
                _ => IsEditing && !IsSaving);

            // ViewModel живёт всё время работы хаба, поэтому отписка не нужна
            AuthService.Instance().AuthChanged += OnAuthChanged;

            CanEdit = AuthService.Instance().IsAdmin;
        }

        private void OnAuthChanged()
        {
            // Событие может прийти не из UI-потока
            var dispatcher = Application.Current?.Dispatcher;

            if (dispatcher != null && !dispatcher.CheckAccess())
                dispatcher.Invoke(UpdateCanEdit);
            else
                UpdateCanEdit();
        }

        private void UpdateCanEdit()
        {
            CanEdit = AuthService.Instance().IsAdmin;

            // Права пропали посреди редактирования (смена пользователя) — выходим из режима
            if (!CanEdit && IsEditing)
                IsEditing = false;
        }

        public string DepartmentCount
        {
            get => _departmentCount;
            set
            {
                _departmentCount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DepartmentCount)));
            }
        }

        public string DocumentCount
        {
            get => _documentCount;
            set
            {
                _documentCount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentCount)));
            }
        }

        public string ExhibitCount
        {
            get => _exhibitCount;
            set
            {
                _exhibitCount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExhibitCount)));
            }
        }

        public string MediaFileCount
        {
            get => _mediaFileCount;
            set
            {
                _mediaFileCount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MediaFileCount)));
            }
        }

        public string MuseumDescription
        {
            get => _museumDescription;
            set
            {
                _museumDescription = value;
                PropertyChanged?.Invoke(this,
                    new PropertyChangedEventArgs(nameof(MuseumDescription)));
            }
        }

        private string _loadError = "";
        public string LoadError
        {
            get => _loadError;
            private set
            {
                _loadError = value;
                OnPropertyChanged(nameof(LoadError));
                OnPropertyChanged(nameof(HasLoadError));
            }
        }

        public bool HasLoadError => !string.IsNullOrEmpty(_loadError);

        public async Task LoadDepartmentCountAsync()
        {
            // Хаб и событие Loaded вызывают загрузку оба — второй параллельный запуск не нужен
            if (_isLoading)
                return;

            _isLoading = true;

            try
            {
                LoadError = "";

                var departmentTask = _apiService.GetAsync<CountResponse>("Department/count");
                var documentTask = _apiService.GetAsync<CountResponse>("Document/count");
                var exhibitTask = _apiService.GetAsync<CountResponse>("Exhibit/count");
                var mediaTask = _apiService.GetAsync<CountResponse>("MediaFile/count");
                var museumTask = _apiService.GetAsync<MuseumInfoResponse>("MuseumInfo");

                await Task.WhenAll(departmentTask, documentTask, exhibitTask, mediaTask, museumTask);

                DepartmentCount = (await departmentTask).Count.ToString();
                DocumentCount = (await documentTask).Count.ToString();
                ExhibitCount = (await exhibitTask).Count.ToString();
                MediaFileCount = (await mediaTask).Count.ToString();

                // Пока администратор печатает, не затираем его текст
                if (!IsEditing)
                    MuseumDescription = (await museumTask).Data?.Description ?? string.Empty;

                _isDescriptionLoaded = true;
            }
            catch (Exception ex)
            {
                // Ошибку показываем отдельно, а не вместо данных
                LoadError = $"Не удалось загрузить данные: {ex.Message}";

                if (!_isDescriptionLoaded)
                {
                    DepartmentCount = "—";
                    DocumentCount = "—";
                    ExhibitCount = "—";
                    MediaFileCount = "—";
                    MuseumDescription = "";
                }
            }
            finally
            {
                _isLoading = false;
                RaiseCommandsChanged();
            }
        }

        private bool _isEditing;

        public bool IsEditing
        {
            get => _isEditing;
            set
            {
                _isEditing = value;
                OnPropertyChanged(nameof(IsEditing));
                RaiseCommandsChanged();
            }
        }

        private bool _isSaving;

        public bool IsSaving
        {
            get => _isSaving;
            private set
            {
                _isSaving = value;
                OnPropertyChanged(nameof(IsSaving));
                RaiseCommandsChanged();
            }
        }

        // Текст в поле редактирования. Основной текст (MuseumDescription) меняется
        // только после успешного сохранения, поэтому «Отмена» ничего не восстанавливает.
        private string _editText = "";

        public string EditText
        {
            get => _editText;
            set
            {
                _editText = value;
                OnPropertyChanged(nameof(EditText));
            }
        }

        private Task StartEdit()
        {
            EditText = MuseumDescription;
            IsEditing = true;

            return Task.CompletedTask;
        }

        private Task CancelEdit()
        {
            IsEditing = false;
            EditText = "";

            return Task.CompletedTask;
        }

        private async Task SaveDescription()
        {
            if (IsSaving)
                return;

            var text = (EditText ?? "").Trim();

            // Ничего не поменялось — просто закрываем редактор
            if (text == MuseumDescription)
            {
                IsEditing = false;
                return;
            }

            IsSaving = true;

            try
            {
                await _apiService.PutAsync<MuseumInfoResponse>(
                    "MuseumInfo",
                    new { Description = text });

                MuseumDescription = text;
                IsEditing = false;
                EditText = "";

                InfoService.Show("Описание музея сохранено");
            }
            catch (Exception ex)
            {
                // Редактор остаётся открытым, набранный текст не теряется
                InfoService.Show($"Ошибка сохранения: {ex.Message}");
            }
            finally
            {
                IsSaving = false;
            }
        }

        private void RaiseCommandsChanged()
        {
            EditDescriptionCommand.RaiseCanExecuteChanged();
            SaveDescriptionCommand.RaiseCanExecuteChanged();
            CancelDescriptionCommand.RaiseCanExecuteChanged();
        }

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}