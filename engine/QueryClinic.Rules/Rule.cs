namespace QueryClinic.Rules;

public abstract class Rule
{
    protected const string Learn = "https://learn.microsoft.com/en-us/sql/";

    public abstract RuleInfo Info { get; }
    public abstract IEnumerable<Finding> Check(Script script);
}
