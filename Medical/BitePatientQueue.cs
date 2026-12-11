using System.Collections.Generic;
namespace AdvancedK9.Medical
{
 internal sealed class BitePatientQueue<T>
 {
  private readonly Queue<T> _pending=new Queue<T>();
  private readonly HashSet<T> _queued=new HashSet<T>();
  internal int Count=>_pending.Count;
  internal bool Enqueue(T patient){if(!_queued.Add(patient))return false;_pending.Enqueue(patient);return true;}
  internal T Dequeue(){var patient=_pending.Dequeue();_queued.Remove(patient);return patient;}
  internal void Clear(){_pending.Clear();_queued.Clear();}
 }
}
