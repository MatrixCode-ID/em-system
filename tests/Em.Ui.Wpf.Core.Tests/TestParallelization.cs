// WPF deadlocks when several UI threads use it for the first time at once: one holds the BAML schema lock and waits
// for the ScrollViewer type initializer, which waits for the ContentPresenter initializer on another thread, which
// waits for that lock. An application has one UI thread, so only parallel test classes can hit it.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]
