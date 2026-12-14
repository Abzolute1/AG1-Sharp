using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// Makes and recycles the transcript's block views for its repeater (v11 stage B, audit D14): a view of the block's kind is taken
/// from the pool when one waits there, else made, and bound to the block; a view the repeater lets go is unbound and waits for
/// another block of its kind. A block that arrived while the reader watched fades in the first time it is shown, and never as
/// it scrolls back into view.
/// </summary>
internal sealed class TranscriptFactory : IElementFactory
{
    private readonly Dictionary<Type, Stack<BlockView>> _pool = [];

    public UIElement GetElement(ElementFactoryGetArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var block = (TranscriptBlock)args.Data;
#if DEBUG
        long started = TimeProvider.System.GetTimestamp();
#endif
        bool pooled = _pool.TryGetValue(Key(block), out Stack<BlockView>? waiting) && waiting.Count > 0;
        BlockView view = pooled ? waiting!.Pop() : Make(block);
#if DEBUG
        long made = TimeProvider.System.GetTimestamp();
        ProbeTimes.Add((pooled ? "pooled " : "make ") + block.GetType().Name, TimeProvider.System.GetElapsedTime(started, made).TotalMilliseconds);
#endif
        view.Bind(block);
#if DEBUG
        ProbeTimes.Add("bind " + block.GetType().Name, TimeProvider.System.GetElapsedTime(made).TotalMilliseconds);
#endif
        if (block.TakeEntrance())
        {
            Motion.Enter(view);
        }
        else
        {
            view.Opacity = 1;
        }

        return view;
    }

    public void RecycleElement(ElementFactoryRecycleArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Element is BlockView view)
        {
            view.Unbind();
            Type kind = Kind(view);
            if (!_pool.TryGetValue(kind, out Stack<BlockView>? waiting))
            {
                waiting = new Stack<BlockView>();
                _pool[kind] = waiting;
            }

            waiting.Push(view);
        }
    }

    private static BlockView Make(TranscriptBlock block) => block switch
    {
        PromptBlock => new PromptView(),
        ContinuedBlock => new ContinuedView(),
        AnswerBlock => new AnswerView(),
        ThinkingBlock => new ThinkingView(),
        WorkBlock => new WorkView(),
        ChangesBlock => new ChangesView(),
        PlanBlock => new PlanView(),
        MockupBlock => new MockupView(),
        OfferBlock => new OfferView(),
        SkillBlock => new SkillView(),
        StatusBlock => new StatusView(),
        _ => new LineView(),
    };

    /// <summary>The pool a block's view waits in: one line view shows both an outcome and a notice.</summary>
    private static Type Key(TranscriptBlock block) => block is OutcomeBlock ? typeof(NoticeBlock) : block.GetType();

    /// <summary>The kind of block a view shows, which is the pool it waits in.</summary>
    private static Type Kind(BlockView view) => view switch
    {
        PromptView => typeof(PromptBlock),
        ContinuedView => typeof(ContinuedBlock),
        AnswerView => typeof(AnswerBlock),
        ThinkingView => typeof(ThinkingBlock),
        WorkView => typeof(WorkBlock),
        ChangesView => typeof(ChangesBlock),
        PlanView => typeof(PlanBlock),
        MockupView => typeof(MockupBlock),
        OfferView => typeof(OfferBlock),
        SkillView => typeof(SkillBlock),
        StatusView => typeof(StatusBlock),
        _ => typeof(NoticeBlock),
    };
}
