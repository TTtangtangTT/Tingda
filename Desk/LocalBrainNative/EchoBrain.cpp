#include "llama.h"
#include <algorithm>
#include <atomic>
#include <cstring>
#include <memory>
#include <mutex>
#include <vector>

// The host serializes work per instance. cancel() is the only operation
// allowed concurrently with loading or inference. No prompt is written to disk.
namespace {
    constexpr int capacity = 4096;
    constexpr int batch_size = 256;
    constexpr int max_answer = 512;
    using emit_fn = int (*)(const char *, int);
    using weights_ptr = std::unique_ptr<llama_model, decltype(&llama_model_free)>;
    using context_ptr = std::unique_ptr<llama_context, decltype(&llama_free)>;
    using sampler_ptr = std::unique_ptr<llama_sampler, decltype(&llama_sampler_free)>;
    struct Engine {
        std::atomic<bool> stop{false};
        weights_ptr model{nullptr, llama_model_free};
        context_ptr ctx{nullptr, llama_free};
        std::vector<llama_token> prefix;
    };
    bool interrupted(void * data) {
        return static_cast<Engine *>(data)->stop.load(std::memory_order_relaxed);
    }
    bool progress(float, void * data) { return !interrupted(data); }
    void quiet(ggml_log_level, const char *, void *) {}
    std::once_flag init;

    // Cache only the common prefix of *identical* token sequences. Nothing
    // from an earlier question may be attended to after the first difference.
    int prefill(Engine & e, std::vector<llama_token> & prompt) {
        auto memory = llama_get_memory(e.ctx.get());
        size_t offset = 0;
        while (offset < e.prefix.size() && offset + 1 < prompt.size() &&
               e.prefix[offset] == prompt[offset]) { ++offset; }
        e.prefix.clear();
        if (!offset || !llama_memory_seq_rm(memory, 0, static_cast<llama_pos>(offset), -1)) {
            llama_memory_clear(memory, false);
            offset = 0;
        }
        while (offset < prompt.size()) {
            if (interrupted(&e)) return 1;
            const auto n = static_cast<int>(std::min<size_t>(batch_size, prompt.size() - offset));
            auto batch = llama_batch_get_one(prompt.data() + offset, n);
            if (llama_decode(e.ctx.get(), batch) != 0) return interrupted(&e) ? 1 : -4;
            offset += n;
        }
        e.prefix.swap(prompt);
        return 0;
    }
}

#define API extern "C" __declspec(dllexport)
API Engine * brain_create() noexcept {
    try {
        std::call_once(init, [] { llama_log_set(quiet, nullptr); llama_backend_init(); });
        return new Engine();
    } catch (...) { return nullptr; }
}
API void brain_destroy(Engine * e) noexcept { delete e; }
API void brain_cancel(Engine * e, int value) noexcept {
    e->stop.store(value != 0, std::memory_order_relaxed);
}
API int brain_load(Engine * e, const char * file, int threads) noexcept {
    try {
        if (e->ctx) return 0;
        auto mp = llama_model_default_params();
        mp.n_gpu_layers = 0;
        mp.progress_callback = progress;
        mp.progress_callback_user_data = e;
        weights_ptr model(llama_model_load_from_file(file, mp), llama_model_free);
        if (interrupted(e)) return 1;
        if (!model) return -1;
        auto cp = llama_context_default_params();
        cp.n_ctx = capacity;
        cp.n_batch = batch_size;
        cp.n_ubatch = batch_size;
        cp.n_threads = threads;
        cp.n_threads_batch = threads;
        cp.abort_callback = interrupted;
        cp.abort_callback_data = e;
        context_ptr ctx(llama_init_from_model(model.get(), cp), llama_free);
        if (interrupted(e)) return 1;
        if (!ctx) return -2;
        e->model = std::move(model);
        e->ctx = std::move(ctx);
        return 0;
    } catch (...) { return -2; }
}
API int brain_generate(Engine * e, const char * text, emit_fn emit) noexcept {
    try {
        if (!e->ctx) return -2;
        if (interrupted(e)) return 1;
        auto vocab = llama_model_get_vocab(e->model.get());
        std::vector<llama_token> prompt(capacity - max_answer);
        const int count = llama_tokenize(vocab, text, static_cast<int>(std::strlen(text)),
            prompt.data(), static_cast<int>(prompt.size()), true, true);
        if (count <= 0) return -3;
        prompt.resize(count);
        if (const int result = prefill(*e, prompt)) return result;
        sampler_ptr chain(llama_sampler_chain_init(llama_sampler_chain_default_params()), llama_sampler_free);
        auto sampler = chain.get();
        llama_sampler_chain_add(sampler, llama_sampler_init_top_k(32));
        llama_sampler_chain_add(sampler, llama_sampler_init_penalties(96, 1.08f, 0.04f, 0.0f));
        llama_sampler_chain_add(sampler, llama_sampler_init_top_p(0.87f, 1));
        llama_sampler_chain_add(sampler, llama_sampler_init_temp(0.32f));
        llama_sampler_chain_add(sampler, llama_sampler_init_dist(LLAMA_DEFAULT_SEED));
        for (int i = 0; i < max_answer; ++i) {
            if (interrupted(e)) return 1;
            auto token = llama_sampler_sample(sampler, e->ctx.get(), -1);
            if (llama_vocab_is_eog(vocab, token)) return 0;
            char bytes[1024];
            const int n = llama_token_to_piece(vocab, token, bytes, sizeof(bytes), 0, false);
            if (n < 0) return -4;
            if (n && !emit(bytes, n)) return 1;
            if (interrupted(e)) return 1;
            auto batch = llama_batch_get_one(&token, 1);
            if (llama_decode(e->ctx.get(), batch) != 0) {
                // An interrupted graph can leave an incomplete KV cache. Do
                // not reuse any of it for the following request.
                e->prefix.clear();
                return interrupted(e) ? 1 : -4;
            }
        }
        return 2;
    } catch (...) {
        e->prefix.clear();
        return -4;
    }
}
