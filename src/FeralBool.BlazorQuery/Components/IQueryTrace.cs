namespace FeralBool.BlazorQuery;

internal interface IQueryTrace
{
    int NextComponent();
    void Rendered(int component, IEnumerable<QueryTarget> keys, int pending);
    void Acknowledged(int component, IEnumerable<QueryTarget> keys);
    void Attach(int component, QueryTarget key);
    void Detach(int component, QueryTarget key);
    void Disposed(int component);
}
