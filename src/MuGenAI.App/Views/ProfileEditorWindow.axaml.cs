using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using MuGenAI.Core.Models;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Views;

public sealed record ProfileEditorResult(
    ServiceId ServiceId,
    string Name,
    string AccentColor);

// Modal dialog for adding a new Muse/Gemini account profile or editing an existing profile's name and badge color.
public sealed partial class ProfileEditorWindow : Window
{
    private readonly bool _isEditMode;
    private readonly List<(string Hex, Button Button)> _swatchButtons = [];
    private ServiceId _selectedService;
    private string _selectedColor;
    private bool _userPickedColor;

    public ProfileEditorWindow()
        : this(existingProfile: null, defaultService: ServiceId.Gemini)
    {
    }

    public ProfileEditorWindow(AccountProfile? existingProfile = null, ServiceId defaultService = ServiceId.Gemini)
    {
        InitializeComponent();

        _isEditMode = existingProfile is not null;
        _selectedService = existingProfile?.ServiceId ?? defaultService;
        _selectedColor = ProfileColorPalette.NormalizeColor(existingProfile?.AccentColor, _selectedService);
        _userPickedColor = _isEditMode;

        if (_isEditMode && existingProfile is not null)
        {
            Title = "Edit Account Profile";
            TitleText.Text = "Edit Account Profile";
            SubtitleText.Text = $"Update label or badge color for {existingProfile.Service.DisplayName} ({existingProfile.FolderName}).";
            HeaderIcon.IconName = "pencil-edit-01";
            SaveButtonText.Text = "Save Changes";
            ProfileNameTextBox.Text = existingProfile.Name;
            MuseServiceButton.IsEnabled = false;
            GeminiServiceButton.IsEnabled = false;
        }
        else
        {
            Title = "Add Account Profile";
            TitleText.Text = "Add Account Profile";
            SubtitleText.Text = "Each account gets an isolated CEF browser profile under data\\profiles\\.";
            HeaderIcon.IconName = "add-01";
            SaveButtonText.Text = "Create Profile";
        }

        BuildColorSwatches();
        UpdateServiceSelectionVisuals();
        UpdateColorSelectionVisuals();

        Opened += (_, _) =>
        {
            ProfileNameTextBox.Focus();
            ProfileNameTextBox.SelectAll();
        };
    }

    private void BuildColorSwatches()
    {
        ColorSwatchPanel.Children.Clear();
        _swatchButtons.Clear();

        foreach (var hex in ProfileColorPalette.Swatches)
        {
            var swatchBrush = new SolidColorBrush(Color.Parse(hex));
            var dot = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = swatchBrush
            };

            var btn = new Button
            {
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(14),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = dot
            };
            ToolTip.SetTip(btn, hex);

            var capturedHex = hex;
            btn.Click += (_, _) =>
            {
                _selectedColor = capturedHex;
                _userPickedColor = true;
                UpdateColorSelectionVisuals();
            };

            _swatchButtons.Add((hex, btn));
            ColorSwatchPanel.Children.Add(btn);
        }
    }

    private void UpdateServiceSelectionVisuals()
    {
        var activeBg = new SolidColorBrush(Color.Parse("#1a2638"));
        var activeBorder = new SolidColorBrush(Color.Parse("#58a6ff"));
        var inactiveBg = new SolidColorBrush(Color.Parse("#0d1117"));
        var inactiveBorder = new SolidColorBrush(Color.Parse("#30363d"));

        var isMuse = _selectedService == ServiceId.Muse;
        MuseServiceButton.Background = isMuse ? activeBg : inactiveBg;
        MuseServiceButton.BorderBrush = isMuse ? activeBorder : inactiveBorder;
        GeminiServiceButton.Background = !isMuse ? activeBg : inactiveBg;
        GeminiServiceButton.BorderBrush = !isMuse ? activeBorder : inactiveBorder;
    }

    private void UpdateColorSelectionVisuals()
    {
        var selectedRing = new SolidColorBrush(Color.Parse("#e6edf3"));
        foreach (var (hex, btn) in _swatchButtons)
        {
            btn.BorderBrush = hex.Equals(_selectedColor, StringComparison.OrdinalIgnoreCase)
                ? selectedRing
                : Brushes.Transparent;
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnSelectMuseClick(object? sender, RoutedEventArgs e)
    {
        if (_isEditMode)
            return;

        _selectedService = ServiceId.Muse;
        if (!_userPickedColor)
            _selectedColor = ProfileColorPalette.GetDefaultColor(ServiceId.Muse);
        UpdateServiceSelectionVisuals();
        UpdateColorSelectionVisuals();
    }

    private void OnSelectGeminiClick(object? sender, RoutedEventArgs e)
    {
        if (_isEditMode)
            return;

        _selectedService = ServiceId.Gemini;
        if (!_userPickedColor)
            _selectedColor = ProfileColorPalette.GetDefaultColor(ServiceId.Gemini);
        UpdateServiceSelectionVisuals();
        UpdateColorSelectionVisuals();
    }

    private void OnNameTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            TrySubmit();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(null);
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e) => TrySubmit();

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void TrySubmit()
    {
        try
        {
            var normalized = ProfileStore.NormalizeAndValidateName(ProfileNameTextBox.Text);
            ValidationErrorText.IsVisible = false;
            Close(new ProfileEditorResult(_selectedService, normalized, _selectedColor));
        }
        catch (ArgumentException ex)
        {
            ValidationErrorText.Text = ex.Message;
            ValidationErrorText.IsVisible = true;
            ProfileNameTextBox.Focus();
        }
    }
}
