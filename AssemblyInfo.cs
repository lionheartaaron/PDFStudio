using System.Runtime.CompilerServices;

// Lets the test project see internal Commands/services (Cli, *Command, ProtectOptions, …)
// without making them public just for testing.
[assembly: InternalsVisibleTo("PDFStudioTests")]
