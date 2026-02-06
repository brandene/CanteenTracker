using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Drawing;
using System.Drawing.Imaging;
using AForge.Video;
using AForge.Video.DirectShow;
using Microsoft.Data.Sqlite;
using ZXing.Windows.Compatibility;

namespace CanteenTracker
{
    public partial class MainWindow : Window
    {
        FilterInfoCollection? filterInfoCollection;
        VideoCaptureDevice? videoCaptureDevice;
        bool isProcessing = false;

        string dbFile = "canteen.db";

        // UPDATED: Now pointing to your Desktop folder
        string photoFolder = @"C:\Users\compu\Desktop\CanteenPhoto";

        public MainWindow()
        {
            InitializeComponent();
            SetupDatabase();
        }

        // --- 1. DATABASE SETUP ---
        private void SetupDatabase()
        {
            using (var conn = new SqliteConnection($"Data Source={dbFile}"))
            {
                conn.Open();
                string sql = @"
                    CREATE TABLE IF NOT EXISTS Users (UserID TEXT PRIMARY KEY, Name TEXT);
                    CREATE TABLE IF NOT EXISTS Logs (LogID INTEGER PRIMARY KEY AUTOINCREMENT, UserID TEXT, ScanDate TEXT);
                    
                    -- TEST USER: ID '1001'
                    INSERT OR IGNORE INTO Users (UserID, Name) VALUES ('1001', 'Branden Diamond');
                ";
                using (var cmd = new SqliteCommand(sql, conn)) { cmd.ExecuteNonQuery(); }
            }
        }

        // --- 2. CAMERA STARTUP ---
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                filterInfoCollection = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                if (filterInfoCollection.Count > 0)
                {
                    videoCaptureDevice = new VideoCaptureDevice(filterInfoCollection[0].MonikerString);
                    videoCaptureDevice.NewFrame += VideoCaptureDevice_NewFrame;
                    videoCaptureDevice.Start();
                }
                else
                {
                    MessageBox.Show("No Camera Found!");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Camera Init Error: " + ex.Message);
            }
        }

        // --- 3. CAMERA LOOP ---
        private void VideoCaptureDevice_NewFrame(object sender, NewFrameEventArgs eventArgs)
        {
            if (isProcessing) return;

            try
            {
                using (Bitmap bitmap = (Bitmap)eventArgs.Frame.Clone())
                {
                    var imageSource = BitmapToImageSource(bitmap);
                    imageSource.Freeze();
                    Dispatcher.Invoke(() => camDisplay.Source = imageSource);

                    // Scan for QR Code
                    var reader = new ZXing.Windows.Compatibility.BarcodeReader();
                    reader.Options.TryHarder = true;
                    var result = reader.Decode(bitmap);

                    if (result != null)
                    {
                        isProcessing = true;
                        string scannedID = result.Text;
                        Dispatcher.Invoke(() => HandleScan(scannedID));
                    }
                }
            }
            catch (Exception) { }
        }

        // --- 4. LOGIC ---
        private void HandleScan(string userId)
        {
            userId = userId.Trim();

            try
            {
                using (var conn = new SqliteConnection($"Data Source={dbFile}"))
                {
                    conn.Open();

                    // Check User
                    var cmdUser = new SqliteCommand("SELECT Name FROM Users WHERE UserID = @id", conn);
                    cmdUser.Parameters.AddWithValue("@id", userId);
                    var userNameObj = cmdUser.ExecuteScalar();

                    if (userNameObj == null)
                    {
                        ShowResult(userId, "UNKNOWN USER", System.Windows.Media.Brushes.Orange);
                        return;
                    }

                    string userName = userNameObj.ToString() ?? "Unknown";
                    string today = DateTime.Now.ToString("yyyy-MM-dd");

                    // Check Logs
                    var cmdCheck = new SqliteCommand("SELECT COUNT(*) FROM Logs WHERE UserID = @id AND ScanDate = @date", conn);
                    cmdCheck.Parameters.AddWithValue("@id", userId);
                    cmdCheck.Parameters.AddWithValue("@date", today);

                    int count = Convert.ToInt32(cmdCheck.ExecuteScalar());

                    if (count > 0)
                    {
                        ShowResult(userName, "ALREADY ATE!", System.Windows.Media.Brushes.Red);
                    }
                    else
                    {
                        var cmdLog = new SqliteCommand("INSERT INTO Logs (UserID, ScanDate) VALUES (@id, @date)", conn);
                        cmdLog.Parameters.AddWithValue("@id", userId);
                        cmdLog.Parameters.AddWithValue("@date", today);
                        cmdLog.ExecuteNonQuery();

                        ShowResult(userName, "ACCESS GRANTED", System.Windows.Media.Brushes.Green);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("DB Error: " + ex.Message);
                ResetScanner();
            }
        }

        // --- 5. SHOW RESULT & PHOTO ---
        private void ShowResult(string name, string status, System.Windows.Media.Brush color)
        {
            lblUserName.Text = name;
            lblStatus.Text = status;
            StatusCard.Background = color;

            string targetID = "1001"; // For testing, we look for 1001.jpg
            string fullPath = Path.Combine(photoFolder, targetID + ".jpg");

            if (File.Exists(fullPath))
            {
                try
                {
                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    imgUserPhoto.ImageSource = bitmap;
                }
                catch
                {
                    imgUserPhoto.ImageSource = null;
                }
            }
            else
            {
                // DEBUG: This tells you where it is looking if it fails
                MessageBox.Show($"Photo Missing!\nLooking for: {fullPath}");
                imgUserPhoto.ImageSource = null;
            }
        }

        private BitmapImage BitmapToImageSource(Bitmap bitmap)
        {
            using (MemoryStream memory = new MemoryStream())
            {
                bitmap.Save(memory, ImageFormat.Bmp);
                memory.Position = 0;
                BitmapImage bitmapimage = new BitmapImage();
                bitmapimage.BeginInit();
                bitmapimage.StreamSource = memory;
                bitmapimage.CacheOption = BitmapCacheOption.OnLoad;
                bitmapimage.EndInit();
                return bitmapimage;
            }
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            ResetScanner();
        }

        private void ResetScanner()
        {
            isProcessing = false;
            lblStatus.Text = "WAITING...";
            StatusCard.Background = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFrom("#333");
            lblUserName.Text = "Scan QR to begin";
            imgUserPhoto.ImageSource = null;
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (videoCaptureDevice != null && videoCaptureDevice.IsRunning)
            {
                videoCaptureDevice.SignalToStop();
                videoCaptureDevice.WaitForStop();
            }
        }
    }
}