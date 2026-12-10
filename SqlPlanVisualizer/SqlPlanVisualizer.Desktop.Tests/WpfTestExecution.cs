using Xunit;
// A WPF erőforrás-gyorsítótára közös a folyamatban; minden teszt saját STA-dispatchert használ.
// A közös erőforrásszótárakat nem töltjük párhuzamosan külön dispatcherekből.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
