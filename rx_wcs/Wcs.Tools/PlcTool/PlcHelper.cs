using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Wcs.ConfigTool;
using Wcs.RedisTool;
using Wcs.LogTool;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Threading.Tasks;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Volo.Abp.DependencyInjection;

namespace Wcs.PlcTool;
    public delegate void PlcTagValueChanged(string plcName, string tagName, PlcTagValue tagNewValue);

    public class PlcHelper : ISingletonDependency, IDisposable
    {
        private readonly LocalPlcSimulation _simulation;
        public bool IsSimulation => _simulation != null;

        /// <summary>在本地模拟模式下下发盘点动作，并记录模拟器的接收结果。</summary>
        public bool WriteSimulatedCheck(string plcName, string tagName, string value,
            IEnumerable<(int Section, int Column)> cells, string action = null)
        {
            bool accepted = _simulation != null && _simulation.Write(plcName, tagName, value, cells);
            return LogWriteResult(action, plcName, tagName, value, accepted,
                accepted ? "模拟器已接收" : "模拟器未接收");
        }
        public void AcknowledgeSimulatedCheckCell() => _simulation?.AcknowledgeCheckCell();
        public void StopSimulatedCheck() => _simulation?.StopCheck();
        public void Dispose() => _simulation?.Dispose();

        private readonly IRedisClient _ecsRedisClient;
        private readonly IRedisClient _plcRedisClient;
        private readonly ILogger<PlcHelper> _logger;
        private readonly IOptions<ConfigOptions> _options;
        private readonly IPlcReadiness _readiness;

        private const string PlcServerRegChannelName = "RegisterChannel"; //向Plc服务注册的通道名称
        private const string TagTempChannelName = "Plc.TriggerTemp"; //Plc触发变量缓存通道名称

        private bool mPlcServerRegistered;
        private string mPlcRedisClientName;

        public PlcHelper(
            IOptions<ConfigOptions> options, 
            ILogger<PlcHelper> logger, 
            IRedisClient plcRedisClient, 
            IRedisClient WcsRedisClient,
            IPlcReadiness readiness = null)
        {
            try
            {
                _options = options;
                _logger = logger;
                _plcRedisClient = plcRedisClient;
                _ecsRedisClient = WcsRedisClient;
                _readiness = readiness;
                if (_options.Value.PlcSimulation)
                {
                    _simulation = new LocalPlcSimulation(_options.Value.PlcSimulationDelayMs,
                        ex => _logger.LogError(ex, "本地 PLC 模拟反馈失败"), new DoorConfiguration(options).Codes);
                    _logger.LogWarning("PLC 模拟已启用：设备反馈由 WCS 内部生成，不连接 PLCServer；盘点默认返回空位。");
                }
                else
                    _plcRedisClient.Build(_options.Value.RedisConnStr, _options.Value.PlcRedisNo);
                _ecsRedisClient.Build(_options.Value.RedisConnStr, _options.Value.DefaultRedisNo);
                
                mPlcServerRegistered = false;
                mPlcRedisClientName = Dns.GetHostName();

                // 外置模式维持启动注册；内嵌模式到设备就绪后的首次写入再注册。
                if (!IsSimulation && _readiness == null) RegisterPlcServerClient();
                if(_options.Value.RemovePlcTagTempValueOnStart)
                {
                    string[] fields = _ecsRedisClient.GetHashFields(TagTempChannelName);
                    _ecsRedisClient.RemoveHashFields(TagTempChannelName, fields);
                }
            }
            catch (Exception ex)
            {
                _simulation?.Dispose();
                _logger.LogCritical(ex, "PLC 客户端初始化失败，停止初始化以避免使用未就绪的模拟器或 Redis 客户端。");
                throw;
            }
        }

        /// <summary>仅关闭本地模拟柜门。复位旧预约时可同时清除窗口有料信号。</summary>
        public bool TryCloseSimulatedDepositDoor(string doorCode, bool clearWindow = false) =>
            _simulation?.TryCloseDepositDoor(doorCode, clearWindow) == true;

        /// <summary>
        /// 判断Plc变量是否存在
        /// </summary>
        /// <param name="plcName"></param>
        /// <param name="tagName"></param>
        /// <returns>true：存在，false：不存在，null：发生错误</returns>
        public bool? IsPlcTagExist(string plcName, string tagName)
        {
            if (IsSimulation) return _simulation.Exists(plcName, tagName);
            try
            {
                return _plcRedisClient.IsKeyExist($"{plcName}.{tagName}");
            }
            catch (Exception e)
            {
                _logger.Error(e.Message);
                return null;
            }
        }

        /// <summary>
        /// 读取Plc变量值
        /// </summary>
        /// <param name="plcName"></param>
        /// <param name="tagName"></param>
        /// <returns>发生错误返回null</returns>
        public PlcTagValue ReadPlcTag(string plcName, string tagName)
        {
            if (IsSimulation) return _simulation.Read(plcName, tagName);
            if (_readiness?.IsReady(plcName) == false) return null;
            try
            {
                string val = _plcRedisClient.GetStringValue($"{plcName}.{tagName}");
                if (val == null)
                {
                    _logger.Error($"PLC变量 {plcName}.{tagName} 不存在，无法读取");
                    return null;
                }

                return JsonConvert.DeserializeObject<PlcTagValue>(val);
            }
            catch (Exception e)
            {
                _logger.Error(e.Message);
                return null;
            }
        }

        /// <summary>
        /// 异步读取Plc变量值
        /// </summary>
        /// <param name="plcName"></param>
        /// <param name="tagName"></param>
        /// <returns>发生错误返回null</returns>
        public async Task<PlcTagValue> ReadPlcTagAsync(string plcName, string tagName)
        {
            if (IsSimulation) return _simulation.Read(plcName, tagName);
            if (_readiness?.IsReady(plcName) == false) return null;
            try
            {
                string val = await _plcRedisClient.GetStringValueAsync($"{plcName}.{tagName}");
                if (val == null)
                {
                    _logger.Error($"PLC变量 {plcName}.{tagName} 不存在，无法读取");
                    return null;
                }

                return JsonConvert.DeserializeObject<PlcTagValue>(val);
            }
            catch (Exception e)
            {
                _logger.Error(e.Message);
                return null;
            }
        }

        /// <summary>
        /// 写入 PLC 点位。指定业务动作时记录点位参数和下发结果。
        /// </summary>
        /// <param name="plcName"></param>
        /// <param name="tagName"></param>
        /// <param name="tagValue"></param>
        /// <param name="action">业务动作和调用方法。心跳等后台写入可留空。</param>
        /// <returns>PLCServer 确认写入或本地模拟器接收时返回 true。</returns>
        public bool WritePlcTag(string plcName, string tagName, string tagValue, string action = null)
        {
            bool Finish(bool succeeded, string result, bool logBackgroundError = false)
            {
                if (action == null && logBackgroundError)
                    _logger.Error($"PLC 写入 {plcName}.{tagName} 失败，{result}");

                return LogWriteResult(action, plcName, tagName, tagValue, succeeded, result);
            }

            if (IsSimulation)
            {
                bool accepted = _simulation.Write(plcName, tagName, tagValue);
                return Finish(accepted, accepted ? "模拟器已接收" : "模拟器拒绝指令");
            }
            if (_readiness?.IsReady(plcName) == false)
                return Finish(false, "设备未就绪，指令未发送");
            string tempChannel = Guid.NewGuid().ToString();//接收写PLC操作结果的临时频道
            try
            {
                if (!mPlcServerRegistered)
                {
                    RegisterPlcServerClient();
                    Thread.Sleep(500);
                }
                if (!mPlcServerRegistered)
                {
                    return Finish(false, "PLCServer 客户端注册失败", logBackgroundError: true);
                }

                bool ret = _plcRedisClient.Publish(mPlcRedisClientName, $"{plcName}@#${tagName}@#${tagValue}@#${tempChannel}");
                
                if (!ret) //Plc服务器没有收到发布
                {
                    RegisterPlcServerClient(); //可能Plc服务被关闭了，尝试重新注册
                    if (!mPlcServerRegistered) //没有注册成功
                    {
                        return Finish(false, "发布指令失败，PLCServer 客户端重新注册失败", logBackgroundError: true);
                    }
                    Thread.Sleep(500);
                    //成功注册，重新尝试写变量
                    ret = _plcRedisClient.Publish(mPlcRedisClientName, $"{plcName}@#${tagName}@#${tagValue}@#${tempChannel}");
                }
                if (!ret)
                {
                    return Finish(false, "发布指令失败，PLCServer 未接收", logBackgroundError: true);
                }

                long point1 = DateTime.Now.Ticks;
                while(true)
                {
                    Thread.Sleep(10);
                    long point2 = DateTime.Now.Ticks;
                    TimeSpan ts = new TimeSpan(point2 - point1);
                    if (ts.TotalMilliseconds > 5000) //超过5s，视为写操作失败
                    {
                        return Finish(false, "等待 PLCServer 写入回执超时，设备是否收到指令待确认", logBackgroundError: true);
                    }

                    string val = _plcRedisClient.GetStringValue(tempChannel);
                    if (val == null) //还未收到写操作的反馈
                        continue;

                    bool validReply = bool.TryParse(val, out ret);
                    _plcRedisClient.RemoveKey(tempChannel);
                    if (!validReply)
                        return Finish(false, "PLCServer 写入回执格式无效", logBackgroundError: true);
                    return Finish(ret, ret ? "PLCServer 确认写入成功" : "PLCServer 返回写入失败");
                }
            }
            catch (Exception e)
            {
                return Finish(false, $"下发过程异常，{e.Message}", logBackgroundError: true);
            }
        }

        /// <summary>以 WCS 业务日志记录一次 PLC 动作的参数及最终下发结果。</summary>
        private bool LogWriteResult(string action, string plcName, string tagName, string value,
            bool succeeded, string result)
        {
            if (action == null)
                return succeeded;

            string mode = IsSimulation ? "模拟" : "真机";
            _logger.Log(succeeded ? LogLevel.Information : LogLevel.Warning, new EventId(-3270, "PlcAction"),
                "PLC 动作 {Action} | 模式 {Mode} | 写入点位 {PlcName}.{TagName} | 下发{Status}，{Result} | 参数 {Parameters}",
                action, mode, plcName, tagName, succeeded ? "成功" : "失败", result,
                DescribeWriteParameters(tagName, value));
            return succeeded;
        }

        /// <summary>解码 DB500 业务参数，保留完整报文供 PLC 联调核对。</summary>
        private static string DescribeWriteParameters(string tagName, string value)
        {
            if (value == null)
                return "null";

            bool gantry = tagName == "Lm_Cmd";
            bool door = tagName != null && tagName.StartsWith("Door", StringComparison.Ordinal) &&
                tagName.EndsWith("_Cmd", StringComparison.Ordinal);
            if (!gantry && !door)
                return JsonConvert.ToString(value);

            byte[] frame = Encoding.Latin1.GetBytes(value);
            string hex = Convert.ToHexString(frame);
            ushort Read(int offset) => BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(offset));

            if (gantry && frame.Length == Db500GantryCommand.FrameLength)
            {
                ushort function = Read(0);
                string face = Read(6) switch { 1 => "1（左）", 2 => "2（右）", var number => number.ToString() };
                string address = $"列={Read(4)}，面={face}，层={Read(8)}，节={Read(10)}，位={Read(12)}，产品号={Read(14)}";
                string extra = function switch
                {
                    1 or 5 => string.Empty,
                    4 => $" | 盘点终点 排={Read(16)}，节={Read(20)}，层={Read(18)}，位={Read(22)}，产品号={Read(24)}",
                    _ => $" | 搬运参数 缓存位={Read(16)}，取档口编号（门锁字段）={Read(18)}，物料码字段={BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(Db500GantryCommand.BarcodeOffset))}"
                };
                return $"功能码={function}，PLC任务号={Read(2)} | 库位字段 {address}{extra} | 报文HEX={hex}";
            }
            if (door && frame.Length == 12)
                return $"功能码={Read(0)}，PLC任务号={Read(2)} | 报文HEX={hex}";
            return $"报文HEX={hex}";
        }

        /// <summary>
        /// 异步写Plc变量
        /// </summary>
        /// <param name="plcName"></param>
        /// <param name="tagName"></param>
        /// <param name="tagValue"></param>
        /// <returns></returns>
        public async Task<bool> WritePlcTagAsync(string plcName, string tagName, string tagValue)
        {
            if (IsSimulation) return _simulation.Write(plcName, tagName, tagValue);
            if (_readiness?.IsReady(plcName) == false) return false;
            string tempChannel = Guid.NewGuid().ToString();//接收写PLC操作结果的临时频道
            try
            {
                if (!mPlcServerRegistered)
                {
                    RegisterPlcServerClient();
                    await Task.Delay(500).ConfigureAwait(false);
                }
                if (!mPlcServerRegistered)
                {
                    _logger.Error($"该客户端在Plc服务器上注册失败,无法将值{tagValue}写入变量{plcName}.{tagName}");
                    return false;
                }

                bool ret = await _plcRedisClient.PublishAsync(mPlcRedisClientName, $"{plcName}@#${tagName}@#${tagValue}@#${tempChannel}");

                if (!ret) //Plc服务器没有收到发布
                {
                    RegisterPlcServerClient(); //可能Plc服务被关闭了，尝试重新注册
                    if (!mPlcServerRegistered) //没有注册成功
                    {
                        string msg = $"Plc服务可能被关闭，客户端{mPlcRedisClientName}在Plc服务器上注册失败,无法写Tag：{plcName}.{tagName}";
                        _logger.Error(msg);
                        return false;
                    }
                    await Task.Delay(500).ConfigureAwait(false);
                    //成功注册，重新尝试写变量
                    ret = await _plcRedisClient.PublishAsync(mPlcRedisClientName, $"{plcName}@#${tagName}@#${tagValue}@#${tempChannel}");
                }
                if (!ret)
                {
                    string msg = $"Plc服务可能被关闭，客户端{mPlcRedisClientName}发布的写变量{plcName}.{tagName}命令没有被PLC服务器接收到";
                    _logger.Error(msg);
                    return false;
                }

                ret = false;
                long point1 = DateTime.Now.Ticks;
                while (true)
                {
                    await Task.Delay(10);
                    long point2 = DateTime.Now.Ticks;
                    TimeSpan ts = new TimeSpan(point2 - point1);
                    if (ts.TotalMilliseconds > 5000) //超过5s，视为写操作失败
                    {
                        string msg = $"客户端{mPlcRedisClientName}发布的写变量{plcName}.{tagName}命令，PLC服务器已接收到，但客户端没有接收到服务器的写Tag结果，已超时";
                        _logger.Error(msg);
                        break;
                    }

                    string val = await _plcRedisClient.GetStringValueAsync(tempChannel);
                    if (val == null) //还未收到写操作的反馈
                        continue;

                    if (!bool.TryParse(val, out ret)) //收到反馈
                    {
                        string msg = $"客户端{mPlcRedisClientName}发布将值{tagValue}写变量{plcName}.{tagName}的命令，PLC服务器反馈写Tag失败";
                        _logger.Error(msg);
                        ret = false;
                    }
                    await _plcRedisClient.RemoveKeyAsync(tempChannel);
                    break;
                }
                return ret;
            }
            catch (Exception e)
            {
                _logger.Error(e.Message);
                return false;
            }
        }

        /// <summary>
        /// 判断Plc变量是否发生变化
        /// </summary>
        /// <param name="plcName"></param>
        /// <param name="tagName"></param>
        /// <returns></returns>
        public bool IsPlcTagValueChange(string plcName, string tagName)
        {
            PlcTagValue value = ReadPlcTag(plcName, tagName);
            if (value == null || value.Quality == EnumQuality.Bad) //PLC变量不存在，或没有读到PLC值
                return false;

            string oldValue = GetPlcTagTemp(plcName, tagName);
            if (oldValue == null) //首次比较，还没有缓存值，将当前值写入缓存值，返回未变化
            {
                SetPlcTagTemp(plcName, tagName, value.Value);
                return false;
            }

            if (oldValue == "ERROR") //读取时，发生错误
            {
                return false;
            }

            if(value.Value == "0") //0表示复位值，返回未变化
            {
                SetPlcTagTemp(plcName, tagName, value.Value);
                return false;
            }

            if (oldValue != value.Value)
            {
                SetPlcTagTemp(plcName, tagName, value.Value);
                return true;
            }

            return false;
        }

        public bool Subscribe(string plcName, string tagName, PlcTagValueChanged handle)
        {
            if (IsSimulation) return _simulation.Subscribe(plcName, tagName, handle);
            if (true != IsPlcTagExist(plcName, tagName))
                return false;

            try
            {
                _plcRedisClient.Subscribe($"{plcName}.{tagName}", (channel, value) => {
                    PlcTagValue v = null;
                    try
                    {
                        v = JsonConvert.DeserializeObject<PlcTagValue>(value);
                    }
                    catch(Exception e)
                    {
                        _logger.Error(e.Message);
                        return;
                    }
                    handle.Invoke(plcName, tagName, v);
                });
                return true;
            }
            catch(Exception ex)
            {
                _logger.Error(ex.Message);
                return false;
            }
        }

        public async Task<bool> SubscribeAsync(string plcName, string tagName, PlcTagValueChanged handle)
        {
            if (IsSimulation) return _simulation.Subscribe(plcName, tagName, handle);
            if (true != IsPlcTagExist(plcName, tagName))
                return false;

            try
            {
                await _plcRedisClient.SubscribeAsync($"{plcName}.{tagName}", (channel, value) => {
                    PlcTagValue v = null;
                    try
                    {
                        v = JsonConvert.DeserializeObject<PlcTagValue>(value);
                    }
                    catch(Exception e)
                    {
                        _logger.Error(e.Message);
                        return;
                    }
                    handle.Invoke(plcName, tagName, v);
                }).ConfigureAwait(false);
                return true;
            }
            catch(Exception ex)
            {
                _logger.Error(ex.Message);
                return false;
            }
        }

        //private
        private bool RegisterPlcServerClient()
        {
            try
            {
                mPlcServerRegistered = _plcRedisClient.Publish(PlcServerRegChannelName, mPlcRedisClientName);
                return mPlcServerRegistered;
            }
            catch (Exception ex)
            {
                _logger.Error(ex.Message);
                mPlcServerRegistered = false;
                return false;
            }
        }

        private string GetPlcTagTemp(string plcName, string tagName)
        {
            try
            {
                return _ecsRedisClient.GetHashValue(TagTempChannelName, $"{plcName}.{tagName}");
            }
            catch (Exception e)
            {
                _logger.Error(e.Message);
                return "ERROR";
            }
        }

        private void SetPlcTagTemp(string plcName, string tagName, string value)
        {
            try
            {
                _ecsRedisClient.SetHashValue(TagTempChannelName, $"{plcName}.{tagName}", value);
            }
            catch (Exception e)
            {
                _logger.Error(e.Message);
            }
        }


    }
