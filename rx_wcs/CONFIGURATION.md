# WCS 配置文件

WCS 使用 `Wcs.HttpApi.Host/appsettings.yaml`，主程序还会按当前环境加载可选的
`appsettings.{Environment}.yaml`，例如 `appsettings.Development.yaml`。
配置节、字段名称和参数值沿用原 JSON 配置；本次仅迁移格式，不调整业务逻辑。

所有 YAML 文件均禁用热重载。修改配置后需要重启 WCS 服务。

项目及配置统一使用 `Wcs`，解决方案入口为 `Wcs.sln`，主程序项目为
`Wcs.HttpApi.Host`。配置节使用 `Wcs`（如 `Wcs:BaseUrl`，对应环境变量
`Wcs__BaseUrl`），OAuth scope 也使用 `Wcs`。
更新已有部署时，需要同步修改旧配置节、环境变量和命令行参数中的名称；
如使用外部认证服务，还需同步注册新的 Swagger 客户端 ID 与 `Wcs` scope。
本地 YAML 中相关名称已更新，历史备份和旧发布目录不作原地修改，部署时应重新发布。

参数说明直接使用 YAML `#` 注释，不作为配置键值保存。旧 JSON 中的
“无人档案库调度配置”“wms与龙门plc对库位的定义”“Mjj配置说明”已改为参数旁的注释。
注释中的时间单位、取值限制及“当前未读取”说明依据本次检查的 WCS 源码。

## 读取范围

- 主程序：原位置替换框架默认的 appsettings JSON 配置源，保留环境配置、
  开发环境 User Secrets、环境变量和命令行参数的原有覆盖顺序。
- `WcsToolsModule` 与静态 `Settings`：维持原有行为，只读取程序目录下的
  `appsettings.yaml`，不新增环境配置或环境变量覆盖。
- EF 设计时工厂：从原来的 Host 目录读取 `appsettings.yaml`。

## 部署与保密

- `appsettings*.yaml` 已设置为复制到构建输出和发布目录。
- `appsettings*.json` 不再复制到构建输出或发布目录。更新已有部署时，
  应先备份并移走旧的 appsettings JSON 文件，避免框架创建主程序时预读取旧文件。
- `appsettings.yaml` 纳入版本控制，保留配置项和中文注释，口令使用
  `__SET_LOCALLY__` 占位符，部署前必须填写实际值并核对环境参数。
  本机原有完整配置保留在工作区，另有被忽略的 `appsettings.yaml.local.bak` 备份；
  工作区实际口令与仓库占位符不同属于预期差异，后续提交前必须排除这些口令变更。
- 本次本地转换保留原 JSON 为 `appsettings.json.bak`，仅供人工回退参考。
  程序不自动回退读取 JSON；恢复旧版本时再配合恢复旧配置文件名。
- 原 `appsettings.json` 曾被 Git 跟踪，即使已有忽略规则仍在版本记录中。
  本次变更删除该跟踪路径；新 YAML 随源码提交和分发。
- 提交前已通过解决方案编译和 YAML 解析检查，未执行设备联调或发布。
## PLC DB500–DB502 联调

PLCServer 点位见 [plc-nodes-db500-502.json](../RenXing_PLCServer/PlcServer.Server/plc-nodes-db500-502.json)。`DBA` 末段为字节数。`DBX` 末段为位号。

| 数据块 | WCS 交互 |
| --- | --- |
| DB500 | 按 2026-12-07 接口写 28 字节龙门命令。物理列、面、层、节、节内位分别位于字节 4、6、8、10、12，面号为 1 左、2 右。每门命令为 12 字节，第 1 门从字节 28 开始，第 22 门从字节 280 开始。任务号沿用 WCS JobId。 |
| DB501 | 读空闲、原点、急停、移栽位置和两类安全状态。读 PLC 心跳，交替写 WCS 心跳。读取门锁闭合位、窗口有档案位和盘点快照，手动开门写对应的触发位。 |
| DB502 | 读 12 字节龙门反馈和每门 12 字节柜门反馈，通过功能码和任务号关联当前工步。 |

点位文件以 `Plc1` 为设备名。PLCServer 使用 `File` 时，将条目并入部署目录 `ConfigFiles/globalsettings.json` 的 `PlcNodeSettings`，用新条目替换对应旧点位。使用 `MySQL` 时，将同名点位更新到 `PlcNodes`，新增点位按现场表规则分配 `NodeId`。切换真机前确认 PLCServer 的 Redis DB 编号与 WCS 的 `PlcRedisNo` 一致，并在 WCS 部署目录将 `Wcs:PlcSimulation` 设为 `false`。

部署对应版本的 WCS 和 PLCServer 模块，并核对 PLC 工程的 DB500 版次。龙门写入点为 `DB500.DBA0.28`，每个 `Door{n}_Cmd` 的写入点为 `DB500.DBA{28 + 12 × (n − 1)}.12`。DB501、DB502 点位沿用现有定义。

龙门物理列和面由 WMS 库位排号按密集架配置换算，层、节、节内位取自 WCS 库位资料。若现场 WMS 排号从「第 1 列右面」依次编到「第 25 列左面」，对应的换算设置为 `MjjColCnt: 25`、`WmsRowCnt: 48`、`WmsFirstRowPos: "Left"`、`WmsFirstRowNo: 0`。正式部署时还需根据设备实际固定列及可达位置配置其余 `Mjj` 参数，并核对两个端面以及第 2 列的左右面。

盘库沿用同面同层流程，起点传列、面，终点按 DB500 定义传库位的 PLC 排号。接口整理表未列出盘库、移库功能码，代码沿用节点命令配置中的盘库 4、移库取放 11/12（种子值），真机执行前需与 PLC 工程核对。

## WCS 与 PLCServer 单进程部署

发布 `Wcs.HttpApi.Host`。发布目录中的基础 `appsettings.yaml` 使用以下设置：

```yaml
Wcs:
  PlcSimulation: false
  EmbeddedPlcServerEnabled: true
```

将现有 PLCServer 的 `ConfigFiles/globalsettings.json` 放在 **WCS 程序目录**下，目录结构仍为 `ConfigFiles/globalsettings.json`。如果现场使用 Log4Net，再把 `ConfigFiles/log4net.config` 一起复制。保留原有的 `PlcSettingSource`、现场驱动及连接参数，使用 File 时确认 `PlcNodeSettings` 已包含新版 DB500 点位。PLCServer 的 `RedisConnString` 应连接 WCS 的同一 Redis，`RedisDBNumForPlcCache` 必须等于 WCS 的 `PlcRedisNo`。

确认现场任务处于可停机状态后，停止独立 PLCServer，启动 WCS 即可。内嵌模块加载点位后启动轮询，设备在首次读取前或掉线时拒绝新指令，停机时停止接单并关闭连接。WCS 的 MySQL 和 Redis 仍按原部署方式运行。内嵌模式只注册设备通信，不加载独立 PLCServer 的 `BackGroundJobs` 配置项，避免历史模拟任务写入假反馈。若现场另有依赖该列表的设备作业，继续使用独立模式，直到该作业完成迁移验证。

回退到独立进程时，将 `EmbeddedPlcServerEnabled` 设为 `false` 后重启 WCS，并使用独立 PLCServer。若启用 `PlcSimulation: true`，WCS 使用自身的本地模拟器。

WCS 启用实体门 `12001`–`12022`，分别对应 PLC 槽位 `1`–`22`。面向设备正面，上排 `1`–`10`、中排 `11`–`16`、下排 `17`–`22`，各排从左到右。上线前按 [柜门布局](DOOR_CONFIGURATION.md) 核对 PLC 实际接线和龙门命令门锁编号。`110xx` 膜料门仅在 `Wcs:PlcSimulation: true` 时启用，其点位由本地模拟器生成。手动开门沿用 WCS 写 `true` 的请求方式，触发位清零时序须与 PLC 程序确认。

盘点通过 `InventorySnapshot` 一次读取 DB501 字节 8–16。每个库位保存后推进计数，`255 → 0` 视为一次递增。地址表没有逐库位确认位，PLC 只保留最新条目，因此现场应确认单条结果保持时间覆盖 PLCServer 与 WCS 的采集、处理周期。计数跳跃时 WCS 会记录缺失、阻止工步完成。现有功能码、反馈状态码及备用字段取值仍需与 PLC 的“系统常数”核对。
