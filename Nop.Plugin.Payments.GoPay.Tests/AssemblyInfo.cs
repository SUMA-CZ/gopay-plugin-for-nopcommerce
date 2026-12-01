using NUnit.Framework;

//the tests share one in-memory database (see BaseNopTest), they cannot run in parallel
[assembly: LevelOfParallelism(1)]
