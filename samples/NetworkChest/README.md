# 服务器生成宝箱

在 Sandbox 可编程项目的「联机」窗口打开双人试玩。生成后，所有距离宝箱 8 米以内的玩家都能看到同一个浮动并旋转的宝箱。每 8 秒服务器销毁它，2 秒后再生成。单机 F5 不会触发这个示例。

## 安装到现有项目

1. 将这里的 `NetworkPrefabs/Chest.prefab` 放在游戏项目的 `NetworkPrefabs` 下，保持相同文件名。该目录与 Game.maxy 同级。
2. 将这里的 `Code/Chest.cs` 放到游戏的 `Code` 中。它给模组添加一个辅助方法，不会覆盖项目已有的联机逻辑。
3. 若已有 `GameModule.ServerStep(GameServer server)`，在方法体内加入一行 `UpdateChest(server);` 即可。如果项目尚未启用脚本联机，在 `Code/ChestSession.cs` 中添加以下内容。

```csharp
using Maxy.Networking;

namespace Sandbox;

public sealed partial class GameModule : INetworkGame
{
    public void Register(NetworkTypes types) { }
    public void ServerStep(GameServer server) => UpdateChest(server);
}
```

4. 等待脚本编译，或在游戏项目目录执行 `dotnet build Code/Game.csproj -c Release` 后打开项目。联网包设为「自动」即可。每端的预制体文件名与内容都要一致。

参见[动态网络预制体](../../Docs/48-NetworkPrefabs.md)。
