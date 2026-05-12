using System;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Intermediario
{
    public partial class Form1 : Form
    {
        private TcpListener serverListener;
        private TcpClient serverClient;
        private TcpClient clientSocket;
        private CancellationTokenSource cts;
        private readonly object logLock = new object();

        public Form1()
        {
            InitializeComponent();
        }

        private async void btnStart_Click(object sender, EventArgs e)
        {
            if (!int.TryParse(txtServerPort.Text.Trim(), out int serverPort) || serverPort <= 0 || serverPort > 65535)
            {
                MessageBox.Show("Ingrese un puerto válido para el socket servidor.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!IPAddress.TryParse(txtClientIP.Text.Trim(), out IPAddress clientIP))
            {
                MessageBox.Show("Ingrese una dirección IP válida para el socket cliente.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!int.TryParse(txtClientPort.Text.Trim(), out int clientPort) || clientPort <= 0 || clientPort > 65535)
            {
                MessageBox.Show("Ingrese un puerto válido para el socket cliente.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetUiRunning(true);
            cts = new CancellationTokenSource();

            try
            {
                serverListener = new TcpListener(IPAddress.Any, serverPort);
                serverListener.Start();
                AppendLog($"Servidor escuchando en puerto {serverPort}.", Color.Green);

                await ConnectClientAsync(clientIP, clientPort, cts.Token);
                _ = AcceptServerConnectionAsync(cts.Token);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error al iniciar los sockets: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                DisconnectSockets();
            }
        }

        private async Task ConnectClientAsync(IPAddress ipAddress, int port, CancellationToken token)
        {
            clientSocket = new TcpClient();
            try
            {
                using (token.Register(() => clientSocket?.Close()))
                {
                    await clientSocket.ConnectAsync(ipAddress, port);
                }

                AppendLog($"Socket cliente conectado a {ipAddress}:{port}.", Color.Red);
                StartBridgeIfReady();
            }
            catch
            {
                clientSocket?.Close();
                clientSocket = null;
                throw;
            }
        }

        private async Task AcceptServerConnectionAsync(CancellationToken token)
        {
            try
            {
                using (token.Register(() => serverListener?.Stop()))
                {
                    serverClient = await serverListener.AcceptTcpClientAsync();
                }

                AppendLog($"Conexión entrante aceptada desde {serverClient.Client.RemoteEndPoint}.", Color.Green);
                StartBridgeIfReady();
            }
            catch (ObjectDisposedException)
            {
                // Listener fue detenido por desconexión.
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    MessageBox.Show($"Error al aceptar conexión entrante: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    DisconnectSockets();
                }
            }
        }

        private void StartBridgeIfReady()
        {
            if (serverClient == null || clientSocket == null)
            {
                return;
            }

            Task.Run(() => ForwardLoop(serverClient.GetStream(), clientSocket.GetStream(), Color.Green, "Servidor -> Cliente"));
            Task.Run(() => ForwardLoop(clientSocket.GetStream(), serverClient.GetStream(), Color.Red, "Cliente -> Servidor"));
        }

        private async Task ForwardLoop(NetworkStream fromStream, NetworkStream toStream, Color color, string direction)
        {
            var buffer = new byte[4096];
            try
            {
                while (cts != null && !cts.IsCancellationRequested)
                {
                    int bytesRead = await fromStream.ReadAsync(buffer, 0, buffer.Length);
                    if (bytesRead == 0)
                    {
                        break;
                    }

                    await toStream.WriteAsync(buffer, 0, bytesRead);
                    string text = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    AppendLog($"{direction}: {text}", color);
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelado.
            }
            catch (Exception ex)
            {
                if (cts != null && !cts.IsCancellationRequested)
                {
                    MessageBox.Show($"Error en el reenvío de datos ({direction}): {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                DisconnectSockets();
            }
        }

        private void AppendLog(string message, Color color)
        {
            if (rtbLog.InvokeRequired)
            {
                rtbLog.Invoke(new Action(() => AppendLog(message, color)));
                return;
            }

            lock (logLock)
            {
                rtbLog.SelectionStart = rtbLog.TextLength;
                rtbLog.SelectionLength = 0;
                rtbLog.SelectionColor = color;
                rtbLog.AppendText(message + Environment.NewLine);
                rtbLog.SelectionColor = rtbLog.ForeColor;
                rtbLog.ScrollToCaret();
            }
        }

        private void btnDisconnect_Click(object sender, EventArgs e)
        {
            DisconnectSockets();
        }

        private void DisconnectSockets()
        {
            try
            {
                cts?.Cancel();
            }
            catch { }

            cts?.Dispose();
            cts = null;

            try { serverListener?.Stop(); } catch { }
            serverListener = null;

            try { serverClient?.Close(); } catch { }
            serverClient = null;

            try { clientSocket?.Close(); } catch { }
            clientSocket = null;

            SetUiRunning(false);
            AppendLog("Desconectado.", Color.Black);
        }

        private void SetUiRunning(bool running)
        {
            btnStart.Enabled = !running;
            btnDisconnect.Enabled = running;
            txtServerPort.Enabled = !running;
            txtClientIP.Enabled = !running;
            txtClientPort.Enabled = !running;
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            using (var dialog = new SaveFileDialog())
            {
                dialog.Filter = "Archivos de texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*";
                dialog.FileName = "log_sockets.txt";
                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    System.IO.File.WriteAllText(dialog.FileName, rtbLog.Text, Encoding.UTF8);
                    MessageBox.Show("Contenido guardado correctamente.", "Guardado", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            DisconnectSockets();
        }

    }
}
