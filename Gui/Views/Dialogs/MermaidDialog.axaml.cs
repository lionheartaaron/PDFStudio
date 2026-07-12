using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Picks a Mermaid diagram type, seeds an editable starter template for it, and returns a
/// fenced <c>```mermaid</c> block ready to drop into the document.
/// </summary>
public partial class MermaidDialog : Window
{
    private readonly ListBox _typeList;
    private readonly TextBox _source;

    // Ordered so the list reads from the most common diagram down. Each entry pairs a
    // friendly label with a template that renders cleanly with the app's Mermaid theme.
    private static readonly (string Label, string Template)[] Templates =
    [
        ("Flowchart", """
            graph TD
                A[Start] --> B{Decision}
                B -->|Yes| C[Do this]
                B -->|No| D[Do that]
                C --> E[End]
                D --> E
            """),
        ("Sequence", """
            sequenceDiagram
                participant A as Alice
                participant B as Bob
                A->>B: Hello Bob, how are you?
                B-->>A: Great, thanks!
                A->>B: See you later.
            """),
        ("Class", """
            classDiagram
                class Animal {
                    +String name
                    +int age
                    +makeSound() void
                }
                Animal <|-- Dog
                Animal <|-- Cat
            """),
        ("State", """
            stateDiagram-v2
                [*] --> Idle
                Idle --> Running : start
                Running --> Idle : stop
                Running --> [*]
            """),
        ("Entity Relationship", """
            erDiagram
                CUSTOMER ||--o{ ORDER : places
                ORDER ||--|{ LINE_ITEM : contains
                CUSTOMER {
                    string name
                    string email
                }
            """),
        ("Gantt", """
            gantt
                title Project Schedule
                dateFormat YYYY-MM-DD
                section Planning
                Research       :a1, 2024-01-01, 7d
                Design         :a2, after a1, 5d
                section Build
                Implementation :a3, after a2, 10d
            """),
        ("Pie chart", """
            pie title Distribution
                "Category A" : 45
                "Category B" : 30
                "Category C" : 25
            """),
        ("Git graph", """
            gitGraph
                commit
                branch develop
                checkout develop
                commit
                checkout main
                merge develop
                commit
            """),
        ("Mindmap", """
            mindmap
              root((Main idea))
                Topic A
                  Sub A1
                  Sub A2
                Topic B
                  Sub B1
            """),
        ("User journey", """
            journey
                title My working day
                section Morning
                  Wake up: 3: Me
                  Coffee: 5: Me
                section Work
                  Write code: 4: Me
                  Review PRs: 3: Me
            """),
    ];

    public MermaidDialog()
    {
        AvaloniaXamlLoader.Load(this);
        _typeList = this.FindControl<ListBox>("TypeList")!;
        _source = this.FindControl<TextBox>("Source")!;

        _typeList.ItemsSource = Templates.Select(t => t.Label).ToList();
        _typeList.SelectedIndex = 0;
    }

    private void OnTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        int i = _typeList.SelectedIndex;
        if (i >= 0 && i < Templates.Length)
            _source.Text = Templates[i].Template;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        var body = (_source.Text ?? "").Trim();
        if (body.Length == 0) { Close(null); return; }
        Close($"```mermaid\n{body}\n```");
    }

    /// <summary>Shows the dialog and returns the fenced Mermaid block, or <c>null</c> if cancelled.</summary>
    public static Task<string?> ShowAsync(Window owner) =>
        new MermaidDialog().ShowDialog<string?>(owner);
}
