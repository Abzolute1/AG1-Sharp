namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// How the local model server is started from the settings of Models → Local models: the backend's <c>llama-server.exe</c> and the
/// exact arguments the Host builds from the model's settings (its file, its address on this PC, its port and every setting). Null
/// <see cref="Executable"/> means it cannot be started from there, and <see cref="Why"/> says why in words. A backend started by its own
/// command (<see cref="OwnCommand"/>) is its program with exactly its own arguments; the Host's are not passed. Such a program may be a
/// launcher that exits once its server answers.
/// </summary>
/// <param name="Executable">The backend's server program; null when there is none to start.</param>
/// <param name="Arguments">Its arguments as one Windows command line.</param>
/// <param name="Model">The model it serves, for the words around it.</param>
/// <param name="Why">Why it cannot be started from the settings; null when it can.</param>
/// <param name="ModelId">The model's id in the Host's library, by which a page knows which model a server it started runs; null when unknown.</param>
/// <param name="OwnCommand">Whether the program is a backend's own command, which may exit with code 0 once its server answers.</param>
public sealed record LocalLaunchPlan(string? Executable, string Arguments, string Model, string? Why = null, string? ModelId = null, bool OwnCommand = false);
