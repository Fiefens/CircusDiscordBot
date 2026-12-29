using System.Text;
using System.Threading.Channels;
using Discord;
using Discord.WebSocket;
using LLama;
using LLama.Common;
using LLama.Sampling;

// Keeps #questions on topic. A local language model reads each message, one at a time,
// and anything that isn't a question is removed.
partial class Program
{
    private static ModelParams? _modelParams;
    private static LLamaWeights? _llamaWeights;

    // one message at a time, so the model never runs twice at once
    private static readonly SemaphoreSlim _llamaSemaphore = new SemaphoreSlim(1, 1);
    private readonly Channel<SocketMessage> _questionQueue = Channel.CreateUnbounded<SocketMessage>();

    private async Task OnMessageReceived(SocketMessage message)
    {
        // ignore bots and anything that isn't a text channel
        if (message.Author.IsBot || message.Channel is not ITextChannel textChannel) return;

        // only #questions is filtered
        if (textChannel.Name.Equals("questions", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"[QUEUE] Queuing message from {message.Author.Username} for evaluation.");
            await _questionQueue.Writer.WriteAsync(message);
        }
    }

    private async Task ProcessQuestionQueueAsync()
    {
        // runs for as long as the bot does
        await foreach (var message in _questionQueue.Reader.ReadAllAsync())
        {
            try
            {
                Console.WriteLine($"[QUESTION] Evaluating message from {message.Author.Username}: \"{message.Content}\"");

                bool isQuestion = await IsQuestionAsync(message.Content);

                if (!isQuestion)
                {
                    Console.WriteLine($"[QUESTION] Deleting non-question from {message.Author.Username}");

                    string userContent = message.Content;
                    if (userContent.Length > 100) userContent = userContent.Substring(0, 97) + "...";

                    await message.DeleteAsync();

                    var dmChannel = await message.Author.CreateDMChannelAsync();
                    await dmChannel.SendMessageAsync($"\"{userContent}\" does not belong in #questions");
                }
                else
                {
                    Console.WriteLine($"[QUESTION] Approved as question.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[QUESTION ERROR] Failed to process message in queue: {ex.Message}");
            }
        }
    }

    private static async Task<bool> IsQuestionAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        Console.WriteLine($"[QUESTION] Evaluating: \"{text}\"");

        await _llamaSemaphore.WaitAsync();
        try
        {
            using var context = _llamaWeights!.CreateContext(_modelParams!);
            var executor = new InteractiveExecutor(context);

            var prompt = $"""
<|start_header_id|>system<|end_header_id|>
You are a strict YES/NO classifier. Determine if the input text is a GENUINE QUESTION — meaning the author wants a response, answer, or reaction from someone else.

DEFINITION OF A QUESTION:
- The author is seeking information, a decision, a recommendation, confirmation, or a response
- Does NOT require a question mark
- Can be informal, grammatically broken, or use slang
- Can imply a question through tone or context (e.g. "anyone seen this?")
- Rhetorical questions that clearly expect a response count

NOT A QUESTION:
- Statements, opinions, or observations — even if they end with "?"
- Sharing news, updates, or personal experiences
- Declarations, announcements, or commands
- Expressions of emotion, enthusiasm, or frustration
- Sarcasm or rhetorical remarks that expect NO actual reply
- Trailing "?" used for dramatic emphasis, not inquiry

TRICKY RULES:
- "i could eat X" = NOT a question (preference statement)
- "i would do X" = NOT a question (hypothetical statement)
- "X is so good" = NOT a question
- "X be like Y" = NOT a question (observation)
- "does X do Y" = YES (genuine inquiry)
- "is X good" = YES (seeking opinion)
- "anyone X?" = YES (seeking response)
- "who/what/when/where/why/how + verb" = almost always YES
- Ending in "right?" or "yeah?" = YES (seeking confirmation)
- "i wonder if X" = NOT a question (self-reflection, no response expected)
- "imagine if X" = NOT a question
- "wish X were Y" = NOT a question

EXAMPLES — NOT A QUESTION (answer NO):
"i ate a popsicle today?" → NO
"the sky is blue?" → NO
"i went to the store today" → NO
"just wanted to say hi" → NO
"i like shibas" → NO
"ella is such a good mod" → NO
"i could eat pizza on saturday" → NO
"that movie was so good" → NO
"bro i love this song" → NO
"i would totally live there" → NO
"lmao this is wild" → NO
"omg same" → NO
"that's so funny" → NO
"i cant believe they did that" → NO
"rip to him honestly" → NO
"nah that aint it" → NO
"i miss when the server was active" → NO
"she really said that huh" → NO
"he really said nothing and left" → NO
"that's actually so true" → NO
"i wish it was friday" → NO
"imagine having to do that every day" → NO
"i feel like pizza tonight" → NO
"feels like it's been forever" → NO
"lowkey been tired all week" → NO
"i wonder if they'll ever fix it" → NO
"i wonder what its like there" → NO
"wish the weather was better" → NO
"this whole situation is a mess" → NO
"anyway moving on" → NO
"not me staying up until 3am again" → NO
"these prices are insane" → NO
"bro no way" → NO
"they really dropped that out of nowhere" → NO
"today was rough" → NO
"just got home finally" → NO
"this game is broken lol" → NO
"honestly could go either way" → NO
"apparently they changed it" → NO
"that patch ruined everything" → NO
"the old version was better" → NO
"everyone is saying that now" → NO
"she be on that grind" → NO
"he definitely did it on purpose" → NO
"nobody tells me anything" → NO
"i swear this happens every time" → NO
"some people just don't get it" → NO
"not gonna lie kind of disappointing" → NO
"at least it's almost the weekend" → NO
"so much for that plan" → NO
"well that escalated quickly" → NO
"gonna log off for a bit" → NO
"back at it again" → NO
"took long enough" → NO
"saw this coming honestly" → NO
"didn't expect that at all" → NO
"glad that's over" → NO
"i've seen worse" → NO
"could be better could be worse" → NO
"dude really said nothing" → NO
"literally no one asked" → NO
"as if that would work" → NO
"that's one way to put it" → NO
"not the worst idea" → NO
"my dog did the funniest thing" → NO
"that update broke my whole setup" → NO
"i've been saying this for months" → NO
"anyway it is what it is" → NO
"nobody ever listens" → NO
"smh every single time" → NO
"i really gotta stop doing that" → NO
"completely forgot about that" → NO
"well that's unfortunate" → NO
"guess we'll find out" → NO
"nice try though" → NO
"imagine caring that much" → NO
"things were different back then" → NO
"different vibes entirely" → NO
"he walked in like he owned the place" → NO
"she handled that terribly" → NO
"they really dropped the ball" → NO
"honestly respect the commitment" → NO
"still not over it" → NO
"this is exactly what i was afraid of" → NO
"no thanks i'm good" → NO
"hard pass on that one" → NO
"we love to see it" → NO
"and just like that it was gone" → NO
"there goes that idea" → NO
"at this point i expect nothing" → NO
"just vibes today" → NO
"already tired and it's monday" → NO
"real ones remember when" → NO
"this hit different at 2am" → NO
"i really need a vacation" → NO

EXAMPLES — IS A QUESTION (answer YES):
"candy or popsicle" → YES
"where shobes at" → YES
"what time is it" → YES
"anyone know a good pizza place" → YES
"does anyone have the link" → YES
"is the event still happening" → YES
"does ella do mod stuff on weekends" → YES
"who was on earlier" → YES
"which one should i get" → YES
"is it worth it" → YES
"you seen the new episode yet" → YES
"anyone up" → YES
"yall watching the game tonight" → YES
"how long does it usually take" → YES
"what did i miss" → YES
"we still doing that tomorrow right" → YES
"is it just me or is it slow today" → YES
"anyone else having issues" → YES
"where do yall usually get that" → YES
"what happened to him" → YES
"can someone help me with this" → YES
"is this the right channel" → YES
"you think it'll come back" → YES
"who won" → YES
"did they ever fix that bug" → YES
"anyone tried it yet" → YES
"what server is everyone on now" → YES
"did something happen while i was gone" → YES
"is she still active here" → YES
"anyone know why it's down" → YES
"yall ever just feel like that" → YES
"does it work on pc too" → YES
"when does it come out" → YES
"is that still a thing" → YES
"you guys seen this" → YES
"what was that one song called" → YES
"did i miss anything important" → YES
"anyone wanna run it back" → YES
"how do yall deal with that" → YES
"she still mod here right" → YES
"is this worth watching" → YES
"we dropping tonight or nah" → YES
"anyone got a spare invite" → YES
"where were you" → YES
"you doing okay" → YES
"is that the new one" → YES
"how has nobody talked about this yet" → YES
"you heard about what happened" → YES
"should i bother" → YES
"which is better for that" → YES
"anyone know if it's still up" → YES
"what even is that" → YES
"did they announce anything" → YES
"you think he'll come back" → YES
"anyone feel like hopping on" → YES
"is this real or edited" → YES
"yall think it's worth the price" → YES
"did it work for you" → YES
"what are yall up to tonight" → YES
"has anyone heard from her" → YES
"you still playing that game" → YES
"is there a way to fix that" → YES
"you think they'll add it" → YES
"anyone know what time that starts" → YES
"can i get a second opinion" → YES
"what's the verdict on that" → YES
"did that actually happen" → YES
"anyone else notice that" → YES
"you available later" → YES
"is this the updated version" → YES
"what's going on with that situation" → YES
"is she okay" → YES
"yall know any good ones" → YES
"did we ever figure that out" → YES
"what's the move tonight" → YES
"where's the best place to get that" → YES
"is that on sale anywhere" → YES
"how does it hold up long term" → YES
"you think it's too late to join" → YES
"anyone else or just me" → YES
"can you even do that" → YES
"did they change something recently" → YES
"is the old one still available" → YES
"you know what's going on with that" → YES
"wait is that today" → YES
"how long ago was that" → YES
"yall catch that" → YES
"is it supposed to do that" → YES
"you still on" → YES
"anyone got experience with that" → YES
"what's been going on lately" → YES
"is there still time" → YES
"what would you do in that situation" → YES
"you coming or nah" → YES
"anyone else get that message" → YES
"is that confirmed" → YES
"did it end up happening" → YES
"bro you good" → YES
"where's everyone at tonight" → YES
"can we talk about this for a sec" → YES
"is that a new thing or has it always been like that" → YES
"you think they know" → YES
"what's the status on that" → YES
"did you end up going" → YES

Reply with only YES or NO.
<|eot_id|><|start_header_id|>user<|end_header_id|>
Is this a question? "{text.Trim()}"
<|eot_id|><|start_header_id|>assistant<|end_header_id|>
""";
            var sb = new StringBuilder();
            await foreach (var token in executor.InferAsync(prompt, new InferenceParams
            {
                MaxTokens = 5,
                AntiPrompts = new[] { "<|eot_id|>", "<|end_of_text|>" },
                SamplingPipeline = new GreedySamplingPipeline()
            }))
                sb.Append(token);

            string result = sb.ToString().Trim();
            bool isQuestion = result.StartsWith("YES", StringComparison.OrdinalIgnoreCase);
            Console.WriteLine($"[QUESTION] Model replied: \"{result}\" → {(isQuestion ? "IS a question" : "NOT a question")}");
            return isQuestion;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[QUESTION] Inference error: {ex.Message}");
            return false;
        }
        finally
        {
            _llamaSemaphore.Release();
        }
    }
}
