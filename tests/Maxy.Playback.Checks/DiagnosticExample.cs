using Maxy.Runtime;

// Example of the script-facing API. All source and object metadata is implicit.
public sealed class DiagnosticExample : Behaviour
{
    public override void Start()
    {
        Log("开始");
        LogWarning("速度过高");
        LogError("目标不存在");
        try { throw new InvalidOperationException("命令失败", new ArgumentException("参数无效")); }
        catch (InvalidOperationException ex) { LogException(ex); }
        Entity.AddComponent<DynamicScript>();
    }

    public override void OnDestroy() => Log("停止");

    sealed class DynamicScript : Behaviour
    {
        public override void Start() => Log("动态组件");
    }
}
