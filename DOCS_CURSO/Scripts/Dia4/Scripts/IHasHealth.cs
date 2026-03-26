/// <summary>
/// Contrato común para cualquier entidad con barra de salud.
/// Implementado por HeroData, MinionData, TowerData y BaseData.
/// WorldHealthBar lo usa para ser agnóstico al tipo concreto.
/// </summary>
public interface IHasHealth
{
    float CurrentHealth { get; }
    float MaximumHealth { get; }
    bool  Alive         { get; }
}
