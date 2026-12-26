using LJC.NetCoreFrameWork.Comm;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Linq;
using LJC.NetCoreFrameWork.EntityBuf;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Diagnostics;

namespace LJC.NetCoreFrameWork.SocketApplication.SocketSTD
{
    public class MessageApp : IDisposable
    {
        private const int MAXBUFFERLEN = 1024 * 1000 * 10;
        private AutoResetEvent _startSign = new AutoResetEvent(false);
        protected volatile Socket socketClient;
        protected Socket socketServer;
        /// <summary>
        /// 保护 socketClient 的读取、替换与发送，避免发送撞上关闭/重连
        /// </summary>
        private readonly object _socketClientLock = new object();
        /// <summary>
        /// 保护 StartClient 的重入判断
        /// </summary>
        private readonly object _startClientLock = new object();
        /// <summary>
        /// 用来收发广播组播
        /// </summary>
        private Socket udpBCSocket;
        /// <summary>
        /// 用来发组播
        /// </summary>
        private UdpClient udpMCClient;
        private Socket udpMCSocket;
        protected bool isStartClient = false;
        protected bool stop = false;
        protected bool errorResume = true;
        protected string ipString;
        protected int ipPort;
        protected bool isStartServer = false;
        private Thread listeningThread = null;

        /// <summary>
        /// 连接状态
        /// </summary>
        public bool IsConnected
        {
            get;
            private set;
        }

        /// <summary>
        /// 是否采用安全连接
        /// </summary>
        protected bool isSecurity = false;
        protected string rsaPubKey = string.Empty;
        protected string rsaRrivateKey = string.Empty;
        /// <summary>
        /// 安全连接key
        /// </summary>
        private string encryKey = string.Empty;

        /// <summary>
        /// 是否正在启动客户端
        /// </summary>
        private volatile bool _isStartingClient = false;

        public event Action OnClientReset;

        private bool _enbaleBCast = false;
        /// <summary>
        /// 是否接收广播
        /// </summary>
        public bool EnableBroadCast
        {
            get
            {
                return _enbaleBCast;
            }
            set
            {
                _enbaleBCast = value;
                if (_enbaleBCast)
                {
                    if (udpBCSocket == null)
                    {
                        udpBCSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                        udpBCSocket.ExclusiveAddressUse = false;
                        udpBCSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                        udpBCSocket.EnableBroadcast = true;
                        udpBCSocket.Bind(new IPEndPoint(IPAddress.Any, SocketApplicationComm.BCAST_PORT));
                        udpBCSocket.ReceiveBufferSize = 32000;
                        udpBCSocket.SendBufferSize = 32000;

                        Task.Run(ReceivingBroadCast);
                    }
                }
            }
        }

        /// <summary>
        /// 是否接收组播
        /// </summary>
        private bool _enableMCast = false;
        public bool EnableMultiCast
        {
            get
            {
                return _enableMCast;
            }
            set
            {
                _enableMCast = value;
                if (_enableMCast)
                {
                    if (udpMCClient == null)
                    {
                        udpMCSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                        udpMCSocket.ExclusiveAddressUse = false;
                        udpMCSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                        //udpMCSocket.EnableBroadcast = true;
                        udpMCSocket.MulticastLoopback = true;
                        udpMCSocket.Ttl = 10;
                        udpMCSocket.Bind(new IPEndPoint(IPAddress.Any, SocketApplicationComm.MCAST_PORT));

                        MulticastOption optionValue = new MulticastOption(SocketApplicationComm.MCAST_ADDR);
                        udpMCSocket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, optionValue);
                        //udpMCSocket.JoinMulticastGroup(SocketApplicationComm.MCAST_ADDR);

                        //udpMCClient = new UdpClient(SocketApplicationComm.MCAST_PORT);
                        //udpMCClient.JoinMulticastGroup(SocketApplicationComm.MCAST_ADDR);

                        Task.Run(ReceivingMultiCast);
                    }
                }
            }
        }

        /// <summary>
        /// 连接状态变化事件
        /// </summary>
        public event Action<bool> OnConnectedStateChanged;

        /// <summary>
        /// 广播
        /// </summary>
        public event Action<Message> OnBroadCast;
        /// <summary>
        /// 组播
        /// </summary>
        public event Action<Message> OnMultiCast;

        public event Action<Exception> Error;

        public event Action<string> Warn;

        public event Action<string> Info;

        public event Action<string> Debug;

        /// <summary>
        /// 对象清理之前的事件
        /// </summary>
        public event Action BeforRelease;

        /// <summary>
        /// 
        /// </summary>
        /// <param name="ip"></param>
        /// <param name="port"></param>
        /// <param name="stop">如果为true,不会断开自动重连</param>
        public MessageApp(string ip, int port, bool errorResume = true, bool isSecurity = false)
        {
            this.ipString = ip;
            this.ipPort = port;
            this.errorResume = errorResume;
            this.isSecurity = isSecurity;
        }

        public MessageApp()
        {

        }

        public bool StartServer()
        {
            try
            {
                if (socketServer == null)
                {
                    socketServer = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    //socketServer.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, 1);
                    socketServer.ReceiveBufferSize = 32000;
                    socketServer.SendBufferSize = 32000;
                    socketServer.NoDelay = true;
                    socketServer.Bind(new IPEndPoint(IPAddress.Any, ipPort));
                }

                socketServer.Listen(int.MaxValue);

                if (!isStartServer)
                {
                    listeningThread = new Thread(Listening);
                    listeningThread.Start();
                }

                isStartServer = true;
                return true;
            }
            catch (Exception e)
            {
                OnError(e);
                return false;
            }
        }

        public void CloseClient()
        {
            try
            {
                Socket s;
                lock (_socketClientLock)
                {
                    s = socketClient;
                    socketClient = null;
                }
                if (s != null)
                {
                    try
                    {
                        s.Shutdown(SocketShutdown.Both);
                    }
                    catch
                    {

                    }
                    s.Close();
                }
                isStartClient = false;
            }
            catch (Exception ex)
            {
                OnError(ex);
            }
        }

        public async ValueTask<bool> StartClient()
        {
            lock (_startClientLock)
            {
                if (_isStartingClient)
                {
                    return false;
                }
                _isStartingClient = true;
            }

            ProcessTraceUtil.StartTrace();
            try
            {
                Socket existingSocket;
                lock (_socketClientLock)
                {
                    existingSocket = socketClient;
                }

                if (existingSocket != null && existingSocket.Connected)
                    return true;

                var existingHandle = "0";
                try
                {
                    existingHandle = (existingSocket?.Handle.ToInt64() ?? 0).ToString();
                }
                catch
                {
                }
                OnDebug(existingHandle + " handle,StartClient...");
                ProcessTraceUtil.Trace(existingHandle + " handle,StartClient...");

                bool isResetClient = false;
                if (existingSocket != null)
                {
                    //先摘除字段，避免其它线程在关闭/重连过程中拿到已释放的 socket
                    lock (_socketClientLock)
                    {
                        if (ReferenceEquals(socketClient, existingSocket))
                        {
                            socketClient = null;
                        }
                    }

                    try
                    {
                        existingSocket.Shutdown(SocketShutdown.Both);
                        OnDebug("Shutdown...");
                        ProcessTraceUtil.Trace("Shutdown...");
                    }
                    catch
                    {
                        OnDebug("Shutdown error...");
                        ProcessTraceUtil.Trace("Shutdown error...");
                    }
                    existingSocket.Close();
                    isResetClient = true;

                    OnDebug("Close...");
                    ProcessTraceUtil.Trace("Close...");
                }

                if (!string.IsNullOrWhiteSpace(encryKey))
                {
                    encryKey = string.Empty;
                }

                var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                clientSocket.ReceiveBufferSize = 32000;
                clientSocket.SendBufferSize = 32000;
                clientSocket.NoDelay = true;
                OnDebug("new Socket");
                try
                {

                    var cancelToken = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    if (!string.IsNullOrEmpty(ipString))
                       await clientSocket.ConnectAsync(IPAddress.Parse(ipString), ipPort, cancelToken.Token).ConfigureAwait(false);
                    else
                       await clientSocket.ConnectAsync(IPAddress.Any, ipPort,cancelToken.Token).ConfigureAwait(false);

                    if (cancelToken.Token.IsCancellationRequested)
                    {
                        OnDebug("SocketError.TimedOut");
                        throw new SocketException((int)SocketError.TimedOut);
                    }

                    OnDebug($"StartClient：Connect {ipString} success...");
                    ProcessTraceUtil.Trace($"StartClient：Connect {ipString} success...");

                    if (isSecurity)
                    {
                        RsaEncryHelper.GenPair(out rsaPubKey, out rsaRrivateKey);
                        var msg = new Message(MessageType.NEGOTIATIONENCRYR);
                        encryKey = null;
                        msg.SetMessageBody(new NegotiationEncryMessage
                        {
                            PublicKey = rsaPubKey
                        });
                        _startSign.Reset();
                        clientSocket.SendMessage(msg, string.Empty);
                        var buffer = ReceivingNext(clientSocket);
                        ThreadPool.QueueUserWorkItem(new WaitCallback(ProcessMessage), buffer);
                        _startSign.WaitOne(30 * 1000);
                        if (string.IsNullOrWhiteSpace(encryKey))
                        {
                            throw new Exception("协商加密失败");
                        }
                    }
                }
                catch (SocketException e)
                {
                    try { clientSocket.Close(); } catch { }
                    OnDebug(string.Format("连接到远程服务器{0}失败，端口:{1}，原因:{2},网络错误号:{3}",
                        ipString, ipPort, e.Message, e.SocketErrorCode));

                    ProcessTraceUtil.Trace(e.Message);
                    var ne = new Exception(string.Format("连接到远程服务器{0}失败，端口:{1}，原因:{2},网络错误号:{3}",
                        ipString, ipPort, e.Message, e.SocketErrorCode));
                    throw ne;

                }
                catch
                {
                    try { clientSocket.Close(); } catch { }
                    OnDebug("throw ...");
                    ProcessTraceUtil.Trace("throw ...");
                    throw;
                }

                //连接成功后再发布到字段，避免发送线程拿到尚未连接好的 socket
                lock (_socketClientLock)
                {
                    socketClient = clientSocket;
                }

                if (!isStartClient && listeningThread == null)
                {
                    listeningThread = new Thread(Receiving);
                    listeningThread.Start();
                    OnDebug("start Receiving ...");
                    ProcessTraceUtil.Trace("start Receiving ...");
                }

                isStartClient = true;
                if (!IsConnected)
                {
                    IsConnected = true;
                    OnConnectedStateChanged?.Invoke(true);
                }
                OnDebug("客户端连接成功");
                ProcessTraceUtil.Trace("客户端连接成功");

                if (isResetClient && OnClientReset != null)
                {
                    OnDebug("OnClientReset");
                    ProcessTraceUtil.Trace("OnClientReset");
                    //重连回调里会同步发送注册服务等消息，放到后台执行，避免阻塞 StartClient 导致 _isStartingClient 长时间为 true
                    var handler = OnClientReset;
                    Task.Run(() =>
                    {
                        try
                        {
                            handler();
                        }
                        catch (Exception ex)
                        {
                            OnError(ex);
                        }
                    });
                }

                return true;
            }
            catch (Exception e)
            {
                OnDebug("StartClient error:" + e.ToString());
                OnError(e);
                //LogManager.LogHelper.Instance.Error("StartClient error", e);

                ProcessTraceUtil.Trace("StartClient error:" + e.ToString());

                return false;
            }
            finally
            {
                _isStartingClient = false;
                OnDebug("set _isStartingClient :false");
                OnDebug(ProcessTraceUtil.PrintTrace());
            }
        }

        public void BroadCast(Message message)
        {
            SocketApplicationComm.Broadcast(this.udpBCSocket, message);
        }

        public void MultiCast(Message message)
        {
            SocketApplicationComm.MulitBroadcast(this.udpMCSocket, message);
        }

        private void ReceivingBroadCast()
        {
            EndPoint endPoint = new IPEndPoint(SocketApplicationComm.BROADCAST_ADDR, SocketApplicationComm.BCAST_PORT);
            while (!stop)
            {
                try
                {

                    byte[] buffer = new byte[SocketApplicationComm.Udp_MTU];
                    int count = this.udpBCSocket.ReceiveFrom(buffer, ref endPoint);

                    if (count == 0)
                        break;

                    //byte[] buffer = new UdpClient().Receive(ref endPoint);

                    ThreadPool.QueueUserWorkItem(new WaitCallback(ProcessBoradCastMessage), buffer);
                }
                catch (Exception e)
                {
                    OnError(e);
                }
            }
        }

        private void ReceivingMultiCast()
        {
            EndPoint multicast = new IPEndPoint(SocketApplicationComm.MCAST_ADDR, SocketApplicationComm.MCAST_PORT + 1);

            while (!stop)
            {
                try
                {

                    byte[] buffer = new byte[SocketApplicationComm.Udp_MTU];
                    this.udpMCSocket.ReceiveFrom(buffer, ref multicast);
                    if (buffer.Count() == 0)
                        break;

                    //byte[] buffer = this.udpMCClient.Receive(ref multicast);


                    ThreadPool.QueueUserWorkItem(new WaitCallback(ProcessMultiCastMessage), buffer);
                }
                catch (Exception e)
                {
                    OnError(e);
                }
            }
        }

        /// <summary>
        /// 读满指定字节数；对端正常关闭时 Receive 返回 0，明确抛出连接已断开
        /// </summary>
        private static void ReceiveExact(Socket s, byte[] buffer, int offset, int count)
        {
            int readLen = 0;
            while (readLen < count)
            {
                int len = s.Receive(buffer, offset + readLen, count - readLen, SocketFlags.None);
                if (len == 0)
                {
                    throw new SocketApplicationException("连接已被对端关闭");
                }
                readLen += len;
            }
        }

        private static byte[] ReceivingNext(Socket s)
        {
            byte[] buff4 = new byte[4];
            ReceiveExact(s, buff4, 0, 4);

            int dataLen = BitConverter.ToInt32(buff4, 0);
            ReceiveExact(s, buff4, 0, 4);
            var crc32 = BitConverter.ToInt32(buff4, 0);


            //MemoryStream ms = new MemoryStream();
            int readLen = 0;

            dataLen -= 4;
            if (dataLen <= 0 || dataLen > MAXBUFFERLEN)
            {
                throw new SocketApplicationException("数据超过了最大允许的长度");
            }
            byte[] buffer = new byte[dataLen];

            //if (SocketApplicationEnvironment.TraceSocketDataBag)
            //{
            //    LogManager.LogHelper.Instance.Debug(s.Handle + "准备接收数据：" + dataLen);
            //}

            while (readLen < dataLen)
            {
                int count = s.Receive(buffer, readLen, dataLen - readLen, SocketFlags.None);

                if (count == 0)
                {
                    throw new SocketApplicationException("连接已被对端关闭");
                }
                readLen += count;
            }

            var calcrc32 = HashEncrypt.GetCRC32(buffer, 0);
            if (calcrc32 != crc32)
            {
                //Exception ex = new Exception("检查校验码出错");
                //ex.Data.Add("crc32", crc32);
                //ex.Data.Add("calcrc32", calcrc32);
                //ex.Data.Add("data", Convert.ToBase64String(buffer));
                //LogManager.LogHelper.Instance.Error("接收数据错误", ex);

                throw new SocketApplicationException("检查校验码出错");
            }

            //if (SocketApplicationEnvironment.TraceSocketDataBag)
            //{
            //    LogManager.LogHelper.Instance.Debug(s.Handle + "接收数据," + readLen + "," + Convert.ToBase64String(buffer));
            //}

            return buffer;
        }

        /// <summary>
        /// 关闭已出错的 socket 快照；仅当字段仍指向它时才摘除，避免误关重连后的新连接
        /// </summary>
        private void CloseBrokenSocket(Socket s)
        {
            if (s == null)
            {
                return;
            }
            lock (_socketClientLock)
            {
                if (ReferenceEquals(socketClient, s))
                {
                    socketClient = null;
                }
            }
            try
            {
                s.Shutdown(SocketShutdown.Both);
            }
            catch
            {

            }
            try
            {
                s.Close();
            }
            catch
            {

            }
        }

        private void Receiving()
        {
            var maxIdelMills = 180 * 1000;
            var idelSleep = 100;
            var idelMills = 0;
            Socket readingSocket = null;
            while (!stop/* && socketClient.Connected*/)
            {
                try
                {
                    var s = socketClient;
                    if (s == null)
                    {
                        //正在重连/尚未连接，等待连接完成；期间负责驱动重试
                        if (errorResume && !_isStartingClient)
                        {
                            StartClient().ConfigureAwait(false);
                            Thread.Sleep(1000);
                        }
                        else
                        {
                            Thread.Sleep(idelSleep);
                        }
                        continue;
                    }
                    readingSocket = s;
                    if (isStartClient || idelMills >= maxIdelMills)
                    {
                        idelMills = 0;
                        var buffer = ReceivingNext(s);
                        readingSocket = null;
                        ThreadPool.QueueUserWorkItem(new WaitCallback(ProcessMessage), buffer);
                    }
                    else if (idelMills < maxIdelMills)
                    {
                        Thread.Sleep(idelSleep);
                        idelMills += idelSleep;
                    }
                }
                catch (SocketApplicationException e)
                {
                    if (!_isStartingClient)
                    {
                        CloseBrokenSocket(readingSocket);
                        readingSocket = null;
                        OnError(e);
                    }
                    Thread.Sleep(1000);
                }
                catch (SocketException e)
                {
                    if (!_isStartingClient)
                    {
                        CloseBrokenSocket(readingSocket);
                        readingSocket = null;
                    }
                    OnError(e);
                    Thread.Sleep(1000);
                }
                catch (Exception e)
                {
                    OnError(e);
                    Thread.Sleep(1000);
                }
            }
            var finalSocket = socketClient;
            lock (_socketClientLock)
            {
                socketClient = null;
            }
            if (finalSocket != null)
            {
                try
                {
                    finalSocket.Shutdown(SocketShutdown.Both);
                }
                catch
                {

                }
                finalSocket.Close();
            }
        }

        private void ProcessMessage(object buffer)
        {
            try
            {
                byte[] data = (byte[])buffer;
                if (!string.IsNullOrWhiteSpace(this.encryKey))
                {
                    data = AesEncryHelper.AesDecrypt(data, this.encryKey);
                }
                Message message = EntityBufCore.DeSerialize<Message>(data);
                if (message.IsMessage(MessageType.NEGOTIATIONENCRYR))
                {
                    var nmsg = message.GetMessageBody<NegotiationEncryMessage>();
                    this.encryKey = Encoding.ASCII.GetString(RsaEncryHelper.RsaDecrypt(Convert.FromBase64String(nmsg.EncryKey), this.rsaRrivateKey));
                    Console.WriteLine("收到加密串:" + encryKey);
                    //LogManager.LogHelper.Instance.Info("通信已经加密:" + encryKey);
                    _startSign.Set();
                }
                else
                {
                    OnMessage(message);
                }
            }
            catch (Exception e)
            {
                OnError(e);
            }
        }

        private void ProcessBoradCastMessage(object buffer)
        {
            try
            {
                byte[] data = (byte[])buffer;
                Message message = EntityBufCore.DeSerialize<Message>(data);

                if (OnBroadCast != null)
                {
                    OnBroadCast(message);
                }
            }
            catch (Exception e)
            {
                OnError(e);
            }
        }

        private void ProcessMultiCastMessage(object buffer)
        {
            try
            {
                byte[] data = (byte[])buffer;
                Message message = EntityBufCore.DeSerialize<Message>(data);

                if (OnMultiCast != null)
                {
                    OnMultiCast(message);
                }
            }
            catch (Exception e)
            {
                OnError(e);
            }
        }

        //private int sendMessageTryCountLimit = 3;
        public bool SendMessage(Message message)
        {
            try
            {
                //与关闭/替换 socket 互斥，避免发送到已释放的 Socket 上
                lock (_socketClientLock)
                {
                    if (socketClient == null)
                    {
                        throw new SocketApplicationException("无套接字");
                    }
                    return socketClient.SendMessage(message, this.encryKey) > 0;
                }
            }
            catch (Exception e)
            {
                OnError(e);
                throw;
            }
        }

        protected virtual void OnMessage(Message message)
        {

        }

        protected virtual void OnError(Exception e)
        {
            if (stop)
                return;

            var s = socketClient;
            if (errorResume && (s == null || !s.Connected))
            {
                if (IsConnected)
                {
                    IsConnected = false;
                    OnConnectedStateChanged?.Invoke(false);
                }

                var handle = "0";
                try
                {
                    handle = (s?.Handle.ToInt64() ?? 0).ToString();
                }
                catch
                {
                }

                e.Data.Add("checksocket", handle + "需要发起重连,_isStartingClient:" + _isStartingClient);
                if (!_isStartingClient)
                {
                    StartClient().ConfigureAwait(false);
                }
            }
            else
            {
                e.Data.Add("errorResume", errorResume);
                e.Data.Add("socketClient.Connected", s != null && s.Connected);
                e.Data.Add("checksocket", "不需要发起重连");
            }

            if (Error != null)
            {
                Error(e);
            }
        }

        protected virtual void OnInfo(string info)
        {
            Info?.Invoke(info);
        }

        protected virtual void OnDebug(string debug)
        {
            Debug?.Invoke(debug);
        }

        protected virtual void OnWarn(string warn)
        {
            Warn?.Invoke(warn);
        }
        #region server

        private void Listening()
        {
            while (!stop)
            {
                try
                {
                    Socket socket = socketServer.Accept();

                    Thread thread = new Thread(new ParameterizedThreadStart(OnSocket));
                    thread.Start(socket);
                }
                catch (Exception e)
                {
                    OnError(e);
                }
            }
            socketServer.Shutdown(SocketShutdown.Both);
            socketServer.Close();
            OnDebug("关闭服务器套接字!");
        }

        private void OnSocket(object obj)
        {
            Socket socket = (Socket)obj;
            socket.NoDelay = true;
            IPEndPoint endPoint = (IPEndPoint)socket.RemoteEndPoint;

            Session appSocket = new Session();

            appSocket.IPAddress = endPoint.Address.ToString();
            appSocket.IsValid = true;
            appSocket.SessionID = SocketApplicationComm.GetSeqNum();
            appSocket.Socket = socket;

            while (appSocket.IsValid && appSocket.Socket.Connected)
            {
                try
                {
                    var buffer = ReceivingNext(socket);

                    //搞成异步的
                    Task.Run(() =>
                    {
                        Message message = EntityBufCore.DeSerialize<Message>(buffer);
                        appSocket.LastSessionTime = DateTime.Now;
                        FormApp(message, appSocket);
                    });
                }
                catch (SessionAbortException exp)
                {
                    OnDebug(exp.Message);
                    break;
                }
                catch (SocketException exp)
                {
                    OnDebug(exp.Message);
                    break;
                }
                catch (Exception exp)
                {
                    OnDebug(exp.Message);
                    OnError(exp);
                }
            }
            socket.Shutdown(SocketShutdown.Both);
            socket.Close();
            OnDebug(string.Format("服务器关闭套接字：{0}", appSocket.SessionID));
        }

        protected virtual void FormApp(Message message, Session session)
        {

        }

        #endregion

        private void Dispose(bool disposed)
        {
            if (disposed)
            {
                if (BeforRelease != null)
                {
                    BeforRelease();
                }

                if (socketServer != null)
                {
                    socketServer.Shutdown(SocketShutdown.Both);
                    socketServer.Close();
                }

                Socket s;
                lock (_socketClientLock)
                {
                    s = socketClient;
                    socketClient = null;
                }
                if (s != null)
                {
                    try
                    {
                        s.Shutdown(SocketShutdown.Both);
                    }
                    catch
                    {

                    }
                    s.Close();
                }

                if (udpBCSocket != null)
                {
                    udpBCSocket.Close();
                }

                if (udpMCClient != null)
                {
                    udpMCClient.DropMulticastGroup(SocketApplicationComm.MCAST_ADDR);
                    udpMCClient.Close();
                }

                stop = true;
                isStartClient = false;

                GC.SuppressFinalize(this);
            }
        }

        public void Dispose()
        {
            Dispose(true);
        }

        ~MessageApp()
        {
            Dispose(false);
        }
    }
}
