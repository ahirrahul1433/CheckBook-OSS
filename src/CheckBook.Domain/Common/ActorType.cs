namespace CheckBook.Domain.Common
{
    /// <summary>
    /// Identifies the actor type that performed an action for audit purposes.
    /// </summary>
    public enum ActorType
    {
        User,
        System,
        Integration,
        Bootstrap
    }
}
