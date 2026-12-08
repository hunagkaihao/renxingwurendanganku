using PlcServer.Cache;
using PlcServer.Devices.IDeviceServices;
using PlcServer.Devices.Models;
using PlcServer.Driver.Base;
using Shared.Logger.ILogger;
using System.Reflection;

namespace PlcServer.Core
{
    public class PlcCore
    {
        private readonly List<PlcBase> mPlcs;
        private readonly PlcConnectionStatus _connectionStatus;
        private readonly CancellationTokenSource mCancelSource;
        private readonly CancellationToken mCancelToken;
        private readonly Dictionary<string, Queue<KeyValuePair<string, string>>> mWriteQueues;
        private readonly ICache mPlcClientListener;
        private readonly IDeviceService mDeviceService;
        private readonly ILog mLogger;
        private readonly object mLock;
        private readonly IServiceProvider mServiceProvider;

        public PlcCore(ICache plcClientListener, IDeviceService deviceService, ILog logger, IServiceProvider serviceProvider,
            PlcConnectionStatus connectionStatus)
        {
            mPlcs = new List<PlcBase>();
            _connectionStatus = connectionStatus;
            mCancelSource = new CancellationTokenSource();
            mCancelToken = mCancelSource.Token;
            mWriteQueues = new Dictionary<string, Queue<KeyValuePair<string, string>>>();
            mLock = new object();
            mLogger = logger;

            mPlcClientListener = plcClientListener;

            //创建Plc实例
            mServiceProvider = serviceProvider;
            mDeviceService = deviceService;
            List<PlcDevice> lstPlcDevice = mDeviceService.GetAllPlcDevices();
            if (lstPlcDevice.Count < 1)
            {
                mLogger.Error("没有关于Plc设备的配置", GetType().FullName);
                return;
            }

            for (int i = 0; i < lstPlcDevice.Count; i++)
            {
                PlcDevice plcDevice = lstPlcDevice[i];
                //[1]
                string? assemblyName = plcDevice.DriverAssemblyName;
                string? className = plcDevice.DriverClassName;
                if (string.IsNullOrEmpty(assemblyName) || string.IsNullOrEmpty(className))
                {
                    string log = $"Plc实例创建失败，程序集或者类名配置错误，程序集：{assemblyName}，类名：{className}";
                    mLogger.Error(log, GetType().FullName);
                    continue;
                }

                //[2]
                Assembly ass = Assembly.Load(assemblyName);
                List<Type> types = ass.GetTypes().Where(t => t.IsClass && t.Name == className).ToList();
                if (types.Count == 0)
                {
                    string log = $"Plc实例创建失败，无法获取程序集{assemblyName}中类型{className}的信息";
                    mLogger.Error(log, GetType().FullName);
                    continue;
                }

                //[3]
                PlcBase? plc = (PlcBase?)mServiceProvider.GetService(types[0]);
                if (plc == null)
                {
                    string log = $"从程序集{assemblyName}创建类型为{className}的Plc实例失败";
                    mLogger.Error(log, GetType().FullName);
                    continue;
                }

                //[4]
                plc.PlcName = plcDevice.PlcName ?? $"Plc{i + 1}";
                plc.ConnParas = plcDevice.ConnectParameter ?? "";
                mPlcs.Add(plc);

                Queue<KeyValuePair<string, string>> queue = new Queue<KeyValuePair<string, string>>();
                mWriteQueues.Add(plc.PlcName, queue);
            }
        }

        private void Enqueue(string plcName, string tagName, string tagValue, string tempClientChannel)
        {
            lock (mLock)
            {
                if (!mCancelToken.IsCancellationRequested && _connectionStatus.IsReady(plcName) &&
                    mWriteQueues.TryGetValue(plcName, out var queue))
                {
                    queue.Enqueue(new KeyValuePair<string, string>($"{tempClientChannel}@#${tagName}", tagValue));
                    return;
                }
            }
            mPlcClientListener.SendClientMessage(tempClientChannel, false.ToString());
        }

        private List<KeyValuePair<string, string>>? DequeueAll(string plcName)
        {
            lock (mLock)
            {
                if (!mWriteQueues.ContainsKey(plcName))
                {
                    mLogger.Error($"出队列，发现队列对应的名为{plcName}的Plc不存在", GetType().FullName);
                    return null;
                }

                Queue<KeyValuePair<string, string>>? queue = mWriteQueues[plcName];
                if (queue == null)
                    return null;

                if (queue.Count < 1)
                    return null;

                List<KeyValuePair<string, string>> lstPair = new List<KeyValuePair<string, string>>();
                while(queue.Count > 0)
                {
                    lstPair.Add(queue.Dequeue());
                }
                return lstPair;
            }
        }

        /// <summary>
        /// 处理客户端的注册请求
        /// </summary>
        /// <param name="listenChannel"></param>
        /// <param name="clientName"></param>
        private void HandlePlcClientRegisterRequest(string listenChannel, 
                                                    string clientName)
        {
            if (string.IsNullOrEmpty(clientName))
            {
                mLogger.Error($"客户端名称为空，为客户端添加Redis消息通道失败", GetType().FullName);
                return;
            }

            if(!mPlcClientListener.AddClientChannel(clientName))
            {
                mLogger.Error($"为客户端{clientName}添加Redis消息通道失败", GetType().FullName);
                return;
            }

            mPlcClientListener.SubscribeClientChannel(clientName, HandleClientMessage);
        }

        private void HandleClientMessage(string msgFromClientChannel, string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                mLogger.Error($"通道{msgFromClientChannel}收到空的\"写\"PLC消息", GetType().FullName);
                return;
            }
            const string separator = "@#$";
            string[] parts = message.Split(separator, 3, StringSplitOptions.None);
            // 末段包含原始字节和反馈频道，报文中的条码字节也可能与分隔符相同。
            int replyStart = parts.Length == 3 ? parts[2].LastIndexOf(separator, StringComparison.Ordinal) : -1;
            if (replyStart < 0)
            {
                mLogger.Error($"通道{msgFromClientChannel}收到\"写\"PLC消息:{message}，格式不正确，正确格式为：Plc名@#$变量名@#$变量值@#$临时频道", GetType().FullName);
                return;
            }
            var keyValue = new KeyValuePair<string, string>(parts[1], parts[2][..replyStart]);
            Enqueue(parts[0], keyValue.Key, keyValue.Value, parts[2][(replyStart + separator.Length)..]);
        }

        /// <summary>顺序执行同一台设备的读取和写入。连接异常时拒绝待写命令，避免重连后补发。</summary>
        private async Task PlcReadAsync(PlcBase plc)
        {
            List<KeyValuePair<string, string>>? pending = null;
            int next = 0;
            try
            {
                if (!plc.IsConnected)
                {
                    _connectionStatus.SetReady(plc.PlcName, false);
                    if (!await plc.ConnectAsync().ConfigureAwait(false))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), mCancelToken).ConfigureAwait(false);
                        return;
                    }
                }

                if (mCancelToken.IsCancellationRequested)
                    return;

                await plc.ReadAllAsync().ConfigureAwait(false);
                lock (mLock)
                    _connectionStatus.SetReady(plc.PlcName, plc.IsConnected && !mCancelToken.IsCancellationRequested);

                pending = DequeueAll(plc.PlcName);
                if (pending == null)
                    return;

                for (; next < pending.Count && _connectionStatus.IsReady(plc.PlcName); next++)
                {
                    var pair = pending[next];
                    string[] parts = pair.Key.Split("@#$");
                    bool written = await plc.WriteTagAsync(parts[1], pair.Value).ConfigureAwait(false);
                    mPlcClientListener.SendClientMessage(parts[0], written.ToString());
                }
            }
            catch (OperationCanceledException) when (mCancelToken.IsCancellationRequested)
            {
                // 设备重连等待随宿主停止取消。
            }
            catch (Exception ex)
            {
                _connectionStatus.SetReady(plc.PlcName, false);
                mLogger.Error($"PLC {plc.PlcName} 轮询失败：{ex.Message}", GetType().FullName);
            }
            finally
            {
                if (pending != null)
                    RejectWrites(pending.Skip(next));
                if (!_connectionStatus.IsReady(plc.PlcName))
                    RejectWrites(DequeueAll(plc.PlcName));
            }
        }

        /// <summary>明确回复未执行的写命令，客户端无需等待写超时。</summary>
        private void RejectWrites(IEnumerable<KeyValuePair<string, string>>? pending)
        {
            if (pending == null)
                return;

            foreach (var pair in pending)
                mPlcClientListener.SendClientMessage(pair.Key.Split("@#$")[0], false.ToString());
        }

        /// <summary>停止接收命令并通知通信循环退出，可由宿主重复调用。</summary>
        public void StopWork()
        {
            lock (mLock)
            {
                mCancelSource.Cancel();
                foreach (var plc in mPlcs)
                    _connectionStatus.SetReady(plc.PlcName, false);
            }
        }

        /// <summary>加载点位并启动设备轮询，退出时等待正在执行的通信并断开设备。</summary>
        public async Task WorkAsync()
        {
            if (mPlcs.Count == 0)
                throw new InvalidOperationException("PLCServer 未加载任何有效 PLC 设备。");

            foreach (var plc in mPlcs)
            {
                plc.LoadTags();
                plc.GroupTags();
                if (plc.GroupQuantity() == 0)
                    throw new InvalidOperationException($"PLC {plc.PlcName} 未加载任何有效点位组。");

                plc.InitCache();
                mLogger.Info($"{plc.PlcName} 已加载 {plc.TagQuantity()} 个点位。", GetType().FullName);
            }

            if (!mPlcClientListener.AddRegisterChannel())
                throw new InvalidOperationException("无法初始化 PLCServer Redis 注册通道。");
            mPlcClientListener.SubscribeRegisterChannel(HandlePlcClientRegisterRequest);

            var active = mPlcs.ToDictionary(plc => plc, _ => Task.CompletedTask);
            try
            {
                while (!mCancelToken.IsCancellationRequested)
                {
                    foreach (var plc in mPlcs)
                    {
                        if (active[plc].IsCompleted && !mCancelToken.IsCancellationRequested)
                            active[plc] = PlcReadAsync(plc);
                    }
                    await Task.Delay(10, mCancelToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (mCancelToken.IsCancellationRequested)
            {
                // 正常宿主停止。
            }
            finally
            {
                StopWork();
                try
                {
                    await Task.WhenAll(active.Values).ConfigureAwait(false);
                }
                finally
                {
                    foreach (var plc in mPlcs)
                        RejectWrites(DequeueAll(plc.PlcName));
                    await Task.WhenAll(mPlcs.Select(plc => plc.DisConnectAsync())).ConfigureAwait(false);
                }
            }
        }
    }
}
