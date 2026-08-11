using System.Security.Cryptography.X509Certificates;
using System.Diagnostics;
using System.IO;

namespace CertManagerApp;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public class MainForm : Form
{
    private readonly ListBox _listBox = new();
    private readonly Button _installButton = new();
    private readonly Button _removeButton = new();
    private readonly Button _openChromeButton = new();
    private readonly Label _statusLabel = new();

    public MainForm()
    {
        Text = "Certificate Manager";
        Width = 520;
        Height = 360;
        StartPosition = FormStartPosition.CenterScreen;

        _listBox.Dock = DockStyle.Top;
        _listBox.Height = 180;
        _listBox.SelectionMode = SelectionMode.One;

        _installButton.Text = "Install certificates";
        _installButton.Width = 140;
        _installButton.Location = new Point(20, 220);
        _installButton.Click += (_, _) => InstallCertificates();

        _removeButton.Text = "Remove certificates";
        _removeButton.Width = 140;
        _removeButton.Location = new Point(180, 220);
        _removeButton.Click += (_, _) => RemoveCertificates();

        _openChromeButton.Text = "Open Chrome";
        _openChromeButton.Width = 140;
        _openChromeButton.Location = new Point(340, 220);
        _openChromeButton.Click += (_, _) => OpenChrome();

        _statusLabel.AutoSize = true;
        _statusLabel.Location = new Point(20, 280);

        Controls.Add(_listBox);
        Controls.Add(_installButton);
        Controls.Add(_removeButton);
        Controls.Add(_openChromeButton);
        Controls.Add(_statusLabel);

        LoadCertificates();
    }

    private void LoadCertificates()
    {
        var folder = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", ".."));
        var certFiles = Directory.GetFiles(folder, "*.cer")
            .OrderBy(x => x)
            .ToList();

        _listBox.Items.Clear();
        foreach (var file in certFiles)
        {
            _listBox.Items.Add(Path.GetFileName(file));
        }
    }

    private void InstallCertificates()
    {
        try
        {
            var folder = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", ".."));
            foreach (var file in Directory.GetFiles(folder, "*.cer"))
            {
                var cert = new X509Certificate2(file);
                using var rootStore = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                rootStore.Open(OpenFlags.ReadWrite);
                rootStore.Add(cert);

                using var caStore = new X509Store(StoreName.CertificateAuthority, StoreLocation.CurrentUser);
                caStore.Open(OpenFlags.ReadWrite);
                caStore.Add(cert);
            }

            _statusLabel.Text = "Certificates installed successfully";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Error: " + ex.Message;
        }
    }

    private void RemoveCertificates()
    {
        try
        {
            var folder = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", ".."));
            foreach (var file in Directory.GetFiles(folder, "*.cer"))
            {
                var cert = new X509Certificate2(file);
                using var rootStore = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                rootStore.Open(OpenFlags.ReadWrite);
                rootStore.Remove(cert);

                using var caStore = new X509Store(StoreName.CertificateAuthority, StoreLocation.CurrentUser);
                caStore.Open(OpenFlags.ReadWrite);
                caStore.Remove(cert);
            }

            _statusLabel.Text = "Certificates removed successfully";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Error: " + ex.Message;
        }
    }

    private void OpenChrome()
    {
        try
        {
            var chromePath = "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe";
            if (!File.Exists(chromePath))
            {
                _statusLabel.Text = "Chrome not found";
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = chromePath,
                Arguments = "--new-window https://example.com"
            });
            _statusLabel.Text = "Chrome launched";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Error: " + ex.Message;
        }
    }
}
