// D05. C++17, ownership changes in normalized W02 observations.
// Each row belongs to the preceding group or the immediately following one.
#include <algorithm>
#include <array>
#include <charconv>
#include <chrono>
#include <cstdint>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string>
#include <string_view>
#include <vector>

namespace {
using I = std::int64_t;
struct Event { I group, step, oldMask, newMask, changedEpoch; };
struct Replay { std::vector<Event> events; std::size_t rows=0, gaps=0; };

I integer(std::string_view token) {
    I value=0;
    auto result=std::from_chars(token.data(), token.data()+token.size(), value);
    if(result.ec!=std::errc{} || result.ptr!=token.data()+token.size() ||
       (token.size()>1 && (token.front()=='0' || (token.front()=='-' && token[1]=='0'))))
        throw std::runtime_error("invalid int64");
    return value;
}

Replay replay(const char* path) {
    std::ifstream input(path);
    std::string line;
    if(!std::getline(input,line) || line!="grip-events/1\tgroup\tstep\tepoch\towner\tsecond")
        throw std::runtime_error("missing version header");
    Replay out;
    I group=0, step=0, epoch=0, held=0;
    while(std::getline(input,line)) {
        if(line.size()>110) throw std::runtime_error("row too long");
        std::string_view row=line;
        std::array<I,5> fields{};
        for(std::size_t i=0; i<fields.size(); ++i) {
            const auto end=row.find('\t');
            if((i+1==fields.size())!=(end==std::string_view::npos))
                throw std::runtime_error("field count");
            fields[i]=integer(row.substr(0,end));
            if(end!=std::string_view::npos) row.remove_prefix(end+1);
        }
        const auto [g,s,e,a,b]=fields;
        if(g<1 || g<group || g-group>1 || s<0 || e<0 || a< -1 || a>1 || b< -1 || b>1 ||
           (b>=0 && (a<0 || a==b))) throw std::runtime_error("range or order");
        const I mask=(a<0?0:1<<a)|(b<0?0:1<<b);
        if(g==group) {
            if(s<=step) throw std::runtime_error("duplicate or reversed step");
            if(s-step!=1) ++out.gaps;
            else if((held & ~mask)!=0) out.events.push_back({g,s,held,mask,e!=epoch});
        }
        group=g; step=s; epoch=e; held=mask;
        ++out.rows;
    }
    if(!input.eof() || !out.rows) throw std::runtime_error("empty or unreadable input");
    return out;
}

// Linux reports the executable's high-water mark without the launcher's RSS.
I peakKiB() {
    std::ifstream status("/proc/self/status");
    std::string field;
    while(status>>field) {
        if(field=="VmHWM:") { I peak; if(status>>peak) return peak; }
        std::getline(status, field);
    }
    return -1;
}
}

int main(int argc,char** argv) try {
    if(argc!=3) throw std::runtime_error("usage: grip-events input.tsv rounds");
    const I rounds=integer(argv[2]);
    if(rounds<1 || rounds>1000) throw std::runtime_error("invalid rounds");
    using Clock=std::chrono::steady_clock;
    std::vector<double> times;
    Replay result;
    for(I i=0;i<rounds;++i) {
        const auto start=Clock::now();
        auto attempt=replay(argv[1]);
        times.push_back(std::chrono::duration<double,std::milli>(Clock::now()-start).count());
        if(i==rounds-1) result=std::move(attempt);
    }
    for(auto e:result.events)
        std::cout<<e.group<<'\t'<<e.step<<'\t'<<e.oldMask<<'\t'<<e.newMask<<'\t'<<e.changedEpoch<<'\n';
    std::sort(times.begin(),times.end());
    std::cerr<<"{\"rows\":"<<result.rows<<",\"gaps\":"<<result.gaps
             <<",\"events\":"<<result.events.size()<<",\"rounds\":"<<rounds
             <<",\"medianMs\":"<<(times[(rounds-1)/2]+times[rounds/2])/2
             <<",\"p95Ms\":"<<times[(95*rounds+99)/100-1]<<",\"peakKiB\":"<<peakKiB()<<"}\n";
    return 0;
} catch (const std::exception& e) {
    std::cerr<<"invalid replay: "<<e.what()<<'\n';
    return 2;
}
