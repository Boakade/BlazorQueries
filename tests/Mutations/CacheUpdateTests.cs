namespace FeralBool.BlazorQuery.Mutations.Tests;

public sealed class CacheUpdateTests
{
    private static readonly QueryKey<int, string> First = new("users", 42);
    private static readonly QueryKey<int, string> Second = new("users", 43);
    private static readonly QueryGroup Users = new("users");
    private static readonly QueryKey<string> List = new("lists");

    [Fact]
    public Task A_response_stores_the_submitted_profile_and_refreshes_overlapping_lists_once() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "original");
            host.Client.SetData(Second, "other");
            host.Client.SetData(List, "old list");
            var profileReads = 0;
            var listReads = 0;
            var listFailure = new HttpRequestException("list failed");
            var profile = await host.WatchAsync(First, _ =>
            {
                profileReads++;
                return Task.FromResult("wrong");
            });
            var list = await host.WatchAsync(List, _ =>
            {
                listReads++;
                return Task.FromException<string>(listFailure);
            });
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var selectedKeys = new List<int>();
            var selectedTargets = new List<int>();
            var routeId = 42;
            var save = form.RenameAndStore((id, _) =>
            {
                Assert.Equal([42], selectedKeys);
                Assert.Equal([42], selectedTargets);
                Assert.Equal(42, id);
                return response.Task;
            }, id =>
            {
                selectedKeys.Add(id);
                return new QueryKey<int, string>("users", id);
            }, options => options.Invalidate(List).Invalidate(First).InvalidateFor(id =>
            {
                selectedTargets.Add(id);
                return new QueryGroup("lists");
            }));
            var write = save.ExecuteAsync(routeId);
            routeId = 43;
            host.Remove(form);
            response.SetResult("saved");

            Assert.Equal("saved", await write);
            Assert.Equal([42], selectedKeys);
            Assert.Equal([42], selectedTargets);
            Assert.Equal("saved", host.Client.GetData(First));
            Assert.Equal("other", host.Client.GetData(new QueryKey<int, string>("users", routeId)));
            Assert.Equal(0, profileReads);
            Assert.Equal(1, listReads);
            Assert.Null(save.Error);
            await UntilAsync(() => profile.Result.Data == "saved" && list.Result.IsError);
            Assert.Same(listFailure, list.Result.Error);
        });

    [Fact]
    public Task A_group_refresh_skips_the_result_key_and_completes_its_pending_read_with_the_response() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var openRead = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken readToken = default;
            var firstReads = 0;
            var secondReads = 0;
            await host.WatchAsync(First, token =>
            {
                firstReads++;
                readToken = token;
                return openRead.Task;
            });
            var reader = host.Client.FetchAsync(First, _ => throw new InvalidOperationException());
            host.Client.SetData(Second, "other");
            await host.WatchAsync(Second, _ =>
            {
                secondReads++;
                return Task.FromResult("refreshed");
            });
            var save = form.RenameAndStore((_, _) => Task.FromResult("saved"), _ => First,
                options => options.Invalidate(Users).Invalidate(First));

            Assert.Equal("saved", await save.ExecuteAsync(42));
            Assert.Equal("saved", await reader);
            Assert.True(readToken.IsCancellationRequested);
            openRead.SetResult("obsolete");
            await Task.Yield();
            Assert.Equal("saved", host.Client.GetData(First));
            Assert.Equal(1, firstReads);
            Assert.Equal(1, secondReads);
            Assert.Equal("refreshed", host.Client.GetData(Second));
        });

    [Fact]
    public Task A_write_without_a_response_invalidates_the_submitted_id_only() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "first");
            host.Client.SetData(Second, "second");
            var request = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var routeId = 42;
            var remove = form.Remove((_, _) => request.Task,
                options => options.InvalidateFor(id => new QueryKey<int, string>("users", id)));

            var write = remove.ExecuteAsync(routeId);
            routeId = 43;
            request.SetResult();
            await write;

            Assert.Equal("refreshed", await host.Client.FetchAsync(First, _ => Task.FromResult("refreshed")));
            Assert.Equal("second", await host.Client.FetchAsync(new QueryKey<int, string>("users", routeId),
                _ => Task.FromResult("wrong")));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_later_successful_submission_wins_in_either_completion_order(bool olderFirst) =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var older = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var newer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = form.RenameAndStore((_, _) => older.Task, _ => First).ExecuteAsync(42);
            var second = form.RenameAndStore((_, _) => newer.Task, _ => First).ExecuteAsync(42);

            if (olderFirst)
            {
                older.SetResult("older");
                Assert.Equal("older", await first);
                newer.SetResult("newer");
            }
            else
            {
                newer.SetResult("newer");
                Assert.Equal("newer", await second);
                older.SetResult("older");
            }

            Assert.Equal("older", await first);
            Assert.Equal("newer", await second);
            Assert.Equal("newer", host.Client.GetData(First));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task An_earlier_response_cannot_replace_a_newer_write_even_after_eviction(bool explicitReplacement) =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var early = form.RenameAndStore((_, _) => delayed.Task, _ => First);
            var write = early.ExecuteAsync(42);
            if (explicitReplacement)
            {
                host.Client.SetData(First, "newer");
            }
            else
            {
                var late = form.RenameAndStore((_, _) => Task.FromResult("newer"), _ => First);
                Assert.Equal("newer", await late.ExecuteAsync(42));
            }

            Assert.False(host.Client.TryGetData(First, out _));
            var current = host.Client.FetchAsync(First, _ => read.Task);
            delayed.SetResult("older");
            Assert.Equal("older", await write);
            Assert.False(current.IsCompleted);
            read.SetResult("current");
            Assert.Equal("current", await current);
        }, gcTime: TimeSpan.Zero);

    [Fact]
    public Task A_later_rejection_does_not_prevent_a_pending_success_or_invalidate_its_targets() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "before");
            host.Client.SetData(List, "original list");
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var early = form.RenameAndStore((_, _) => delayed.Task, _ => First);
            var late = form.RenameAndStore((_, _) => Task.FromException<string>(new HttpRequestException()),
                _ => First, options => options.InvalidateFor(_ => List));
            var write = early.ExecuteAsync(42);

            await Assert.ThrowsAsync<HttpRequestException>(() => late.ExecuteAsync(42));
            Assert.Equal("before", host.Client.GetData(First));
            Assert.Equal("original list", await host.Client.FetchAsync(List, _ => Task.FromResult("wrong")));
            delayed.SetResult("saved");
            Assert.Equal("saved", await write);
            Assert.Equal("saved", host.Client.GetData(First));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task An_older_response_cannot_replace_a_refresh_from_a_later_write(bool pending) =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "before");
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var refresh = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var early = form.RenameAndStore((_, _) => delayed.Task, _ => First);
            var later = form.Remove((_, _) => Task.CompletedTask, options =>
                options.Invalidate(pending ? Users : First));

            var write = early.ExecuteAsync(42);
            await later.ExecuteAsync(42);
            var read = host.Client.FetchAsync(First, _ => refresh.Task);
            if (!pending)
            {
                refresh.SetResult("current");
                Assert.Equal("current", await read);
            }

            delayed.SetResult("older");
            Assert.Equal("older", await write);
            if (pending)
            {
                Assert.False(read.IsCompleted);
                refresh.SetResult("current");
            }
            Assert.Equal("current", await read);
            Assert.Equal("current", host.Client.GetData(First));
        });

    [Fact]
    public Task Clearing_the_session_in_a_throwing_read_callback_cancels_the_save() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(List, "before");
            await host.WatchAsync(List, _ => Task.FromResult("obsolete"));
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var read = host.Client.FetchAsync(First, token =>
            {
                token.Register(() =>
                {
                    host.Client.Clear();
                    throw new InvalidOperationException("service callback");
                });
                return response.Task;
            });
            var save = form.RenameAndStore((_, _) => Task.FromResult("saved"), _ => First,
                options => options.Invalidate(List));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save.ExecuteAsync(42));
            response.SetResult("obsolete");
            Assert.Equal("saved", await read);
            Assert.False(save.IsPending || save.IsError);
            Assert.False(host.Client.TryGetData(First, out _));
            Assert.False(host.Client.TryGetData(List, out _));
        });

    [Fact]
    public Task A_throwing_read_cancellation_callback_cannot_skip_the_list_invalidation() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(List, "before");
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var read = host.Client.FetchAsync(First, token =>
            {
                token.Register(() => throw new InvalidOperationException("service callback"));
                return response.Task;
            });
            var save = form.RenameAndStore((_, _) => Task.FromResult("saved"), _ => First,
                options => options.Invalidate(List));

            await Assert.ThrowsAsync<AggregateException>(() => save.ExecuteAsync(42));
            Assert.False(save.IsError);
            Assert.Equal("saved", await read);
            response.SetResult("obsolete");
            Assert.Equal("updated", await host.Client.FetchAsync(List, _ => Task.FromResult("updated")));
        });

    [Fact]
    public Task Canceling_a_list_refresh_wait_keeps_the_confirmed_response_without_another_profile_read() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "before");
            host.Client.SetData(List, "old list");
            var reads = 0;
            await host.WatchAsync(First, _ =>
            {
                reads++;
                return Task.FromResult("redundant");
            });
            var refresh = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await host.WatchAsync(List, _ => refresh.Task);
            using var caller = new CancellationTokenSource();
            var save = form.RenameAndStore((_, _) => Task.FromResult("saved"), _ => First,
                options => options.Invalidate(List));

            var write = save.ExecuteAsync(42, caller.Token);
            Assert.True(save.IsPending);
            Assert.Equal("saved", host.Client.GetData(First));
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
            Assert.Equal(0, reads);
            Assert.Equal("saved", host.Client.GetData(First));
            refresh.SetResult("updated");
            await UntilAsync(() => host.Client.GetData(List) == "updated");
        });

    [Fact]
    public Task Canceling_an_issued_response_reconciles_its_key_and_selected_targets_once() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "before");
            host.Client.SetData(List, "old list");
            var profileReads = 0;
            var listReads = 0;
            await host.WatchAsync(First, _ =>
            {
                profileReads++;
                return Task.FromResult("reconciled");
            });
            await host.WatchAsync(List, _ =>
            {
                listReads++;
                return Task.FromResult("new list");
            });
            using var caller = new CancellationTokenSource();
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var save = form.RenameAndStore((_, _) => delayed.Task, _ => First,
                options => options.InvalidateFor(_ => List).Invalidate(Users));
            var write = save.ExecuteAsync(42, caller.Token);
            caller.Cancel();

            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
            Assert.Equal(caller.Token, error.CancellationToken);
            delayed.SetResult("obsolete");
            await UntilAsync(() => host.Client.GetData(First) == "reconciled" && host.Client.GetData(List) == "new list");
            Assert.Equal(1, profileReads);
            Assert.Equal(1, listReads);
            Assert.Null(save.Error);
        });

    [Fact]
    public Task A_cancelled_response_invalidates_its_result_key_when_no_group_includes_it() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "before");
            using var caller = new CancellationTokenSource();
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var save = form.RenameAndStore((_, _) => delayed.Task, _ => First);
            var write = save.ExecuteAsync(42, caller.Token);
            caller.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
            Assert.Equal("current", await host.Client.FetchAsync(First, _ => Task.FromResult("current")));
            delayed.SetResult("obsolete");
            await Task.Yield();
            Assert.Equal("current", host.Client.GetData(First));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Ending_the_scope_or_clearing_the_session_discards_an_issued_response(bool dispose) =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var save = form.RenameAndStore((_, _) => delayed.Task, _ => First,
                options => options.InvalidateFor(_ => List));
            var write = save.ExecuteAsync(42);

            if (dispose)
            {
                ((IDisposable)host.Client).Dispose();
            }
            else
            {
                host.Client.Clear();
                host.Client.SetData(First, "new session");
                host.Client.SetData(List, "new list");
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
            delayed.SetResult("obsolete");
            await Task.Yield();
            Assert.False(save.IsPending || save.IsError);
            if (!dispose)
            {
                Assert.Equal("new session", await host.Client.FetchAsync(First, _ => Task.FromResult("wrong")));
                Assert.Equal("new list", await host.Client.FetchAsync(List, _ => Task.FromResult("wrong")));
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_newer_update_during_selection_wins_over_the_original_submission(bool explicitUpdate) =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var newer = form.RenameAndStore((_, _) => Task.FromResult("newer"), _ => First);
            Task<string>? nested = null;
            var older = form.RenameAndStore((_, _) => Task.FromResult("older"), _ =>
            {
                if (explicitUpdate)
                {
                    host.Client.SetData(First, "newer");
                }
                else
                {
                    nested = newer.ExecuteAsync(42);
                }
                return First;
            });

            Assert.Equal("older", await older.ExecuteAsync(42));
            if (nested != null)
            {
                Assert.Equal("newer", await nested);
            }
            Assert.Equal("newer", host.Client.GetData(First));
        });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public Task An_invalidation_during_selection_supersedes_only_matching_results(bool matches, bool group) =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "before");
            QueryTarget target = group ? Users : First;
            var invalidate = form.Remove((_, _) => Task.CompletedTask,
                options => options.Invalidate(matches ? target : Second));
            var invalidation = Task.CompletedTask;
            var save = form.RenameAndStore((_, _) => Task.FromResult("saved"), _ =>
            {
                invalidation = invalidate.ExecuteAsync(42);
                return First;
            });

            Assert.Equal("saved", await save.ExecuteAsync(42));
            await invalidation;
            var value = await host.Client.FetchAsync(First, _ => Task.FromResult("refreshed"));
            Assert.Equal(matches ? "refreshed" : "saved", value);
        });

    [Fact]
    public Task A_callback_failure_keeps_the_handle_pending_until_the_active_list_refresh_finishes() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(List, "before");
            var refresh = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await host.WatchAsync(List, _ => refresh.Task);
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var read = host.Client.FetchAsync(First, token =>
            {
                token.Register(() => throw new InvalidOperationException("service callback"));
                return response.Task;
            });
            var save = form.RenameAndStore((_, _) => Task.FromResult("saved"), _ => First,
                options => options.Invalidate(List));

            var write = save.ExecuteAsync(42);
            Assert.Equal("saved", await read);
            response.SetResult("obsolete");
            Assert.True(save.IsPending);
            await Assert.ThrowsAsync<InvalidOperationException>(() => save.ExecuteAsync(42));
            refresh.SetResult("updated");
            await Assert.ThrowsAsync<AggregateException>(() => write);
            Assert.False(save.IsPending || save.IsError);
            Assert.Equal("updated", host.Client.GetData(List));
        });

    [Fact]
    public Task A_selector_that_clears_the_client_cannot_submit_or_invalidate_in_the_new_session() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var calls = 0;
            var save = form.RenameAndStore((_, _) =>
            {
                calls++;
                return Task.FromResult("wrong");
            }, _ => First, options => options.InvalidateFor(_ =>
            {
                host.Client.Clear();
                host.Client.SetData(First, "current");
                return First;
            }));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save.ExecuteAsync(42));

            Assert.Equal(0, calls);
            Assert.Null(save.Error);
            Assert.Equal("current", await host.Client.FetchAsync(First, _ => Task.FromResult("wrong")));
        });

    private static async Task UntilAsync(Func<bool> ready)
    {
        for (int i = 0; i < 1000 && !ready(); i++)
        {
            await Task.Yield();
        }

        Assert.True(ready());
    }
}
