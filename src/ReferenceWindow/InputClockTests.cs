using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static class InputClockTests {
    internal static int Run() {
        int count=0;
        void Check(bool value,string code){if(!value)throw new InvalidDataException("input_clock_test_"+code);count++;}
        const string game="synthetic";
        const string name="20261218-0100000000000Z-synthetic.csv";
        var utc=new DateTimeOffset(2026,12,18,1,0,0,TimeSpan.Zero);
        string Row(long ms,string kind)=>ms+","+kind+","+string.Join(',',Enumerable.Repeat("0",InputClock.ContractHeader.Split(',').Length-2));
        InputClockResult Read(params (long Ms,string Kind)[] rows)=>InputClock.Parse(Encoding.UTF8.GetBytes(InputClock.ContractHeader+"\n"+string.Join('\n',rows.Select(r=>Row(r.Ms,r.Kind)))),name,game,utc,700);
        bool Has(InputClockResult r,string code)=>r.Issues.Any(i=>i.Code==code);
        var valid=Read((0,"start"),(10,"sample"),(10,"mark"),(50,"pause"),(1000,"resume"),(1010,"sample"),(1100,"stop"));
        Check(valid.StructurallyValid,"valid");Check(valid.Samples==3&&valid.Markers==1,"snapshot_counts");
        Check(valid.Pauses==1&&valid.Resumes==1&&valid.Stops==1,"boundary_counts");
        Check(valid.EqualTimestampPairs==1,"equal_allowed");
        Check(Math.Abs(valid.ObservedActiveSeconds-.15)<1e-9,"active_seconds");
        Check(Math.Abs(valid.ObservedPausedSeconds-.95)<1e-9,"paused_seconds");
        Check(valid.SampleIntervalsWithinActiveSegments.Count==1&&valid.SampleIntervalsWithinActiveSegments.MaximumMs==0,"pause_splits_cadence");
        Check(valid.ActiveEventlessGapsOver100Ms==0,"pause_not_gap");
        Check(valid.Windows[0].Expected30HzTicks==18000,"f0_expected");
        Check(valid.Windows[0].ObservedSample30HzTicks==2,"actual_bins_only");
        Check(valid.Windows[0].FullyActive30HzTicks==4,"full_active_tick_cells");
        Check(valid.InputStartOffsetVideoSeconds==0,"utc_offset");
        Check(!valid.ActiveTailUnclosed,"closed");
        var pausedStop=Read((0,"start"),(1,"sample"),(10,"pause"),(300,"stop"));
        Check(pausedStop.StructurallyValid&&pausedStop.ObservedActiveSeconds==.01,"stop_while_paused");
        Check(Has(Read((1,"start"),(2,"sample"),(3,"stop")),"invalid_start_boundary"),"start_zero");
        Check(Has(Read((0,"start"),(1,"sample")),"stop_count_mismatch"),"missing_stop");
        Check(Read((0,"start"),(1,"sample")).ActiveTailUnclosed,"unclosed_tail");
        Check(Has(Read((1,"sample"),(2,"stop")),"start_count_mismatch"),"missing_start");
        Check(Has(Read((0,"start"),(1,"resume"),(2,"sample"),(3,"stop")),"invalid_resume_transition"),"resume_order");
        Check(Has(Read((0,"start"),(1,"pause"),(2,"pause"),(3,"stop")),"invalid_pause_transition"),"double_pause");
        Check(Has(Read((0,"start"),(1,"pause"),(2,"mark"),(3,"stop")),"snapshot_outside_active_interval"),"paused_marker");
        Check(Has(Read((0,"start"),(2,"sample"),(1,"stop")),"decreasing_timestamp"),"monotonic");
        Check(Has(Read((0,"start"),(1,"sample"),(2,"stop"),(3,"sample")),"row_after_stop"),"after_stop");
        Check(Has(Read((0,"start"),(1,"start"),(2,"sample"),(3,"stop")),"start_count_mismatch"),"duplicate_start");
        Check(Has(Read((0,"start"),(1,"sample"),(2,"stop"),(3,"stop")),"stop_count_mismatch"),"duplicate_stop");
        var gap=Read((0,"start"),(100,"sample"),(201,"mark"),(1202,"stop"));
        Check(gap.ActiveEventlessGapsOver100Ms==2&&gap.ActiveEventlessGapTotalMs==1102,"strict_gap_threshold");
        Check(gap.ActiveEventlessIntervals.From34To100==1&&gap.ActiveEventlessIntervals.Over1000==1,"histogram");
        Check(InputClock.Distribution([1,2,3,4,5]).P95Ms==5,"nearest_rank");
        Check(InputClock.Distribution([]).P50Ms==null,"empty_distribution");
        string minimal=InputClock.ContractHeader+"\n"+Row(0,"start")+"\n"+Row(10,"sample")+"\n"+Row(20,"stop");
        InputClockResult Parse(string value,string file=name,double duration=700,DateTimeOffset? origin=null)=>InputClock.Parse(Encoding.UTF8.GetBytes(value),file,game,origin??utc,duration);
        Check(Has(Parse("incorrect\n"+Row(0,"start")),"header_contract_mismatch"),"header_mismatch");
        Check(Has(Parse(minimal+"\ninvalid"),"column_count_mismatch"),"bad_columns");
        Check(Has(Parse(minimal.Replace("10,sample","-1,sample")),"invalid_timestamp"),"negative_timestamp");
        Check(Has(Parse(minimal.Replace("10,sample","10,unknown")),"unknown_event_kind"),"unknown_kind");
        Check(Has(Parse(minimal.Replace("10,sample,0,0","10,sample,2,0")),"invalid_snapshot_structure"),"invalid_axis");
        Check(Has(Parse(minimal.Replace("0,start,0,0","0,start,1,0")),"invalid_snapshot_structure"),"nonzero_boundary");
        Check(Has(Parse(minimal.Replace("10,sample,0,0","10,sample,0.0,0")),"invalid_snapshot_structure"),"integer_format");
        Check(Has(Parse(minimal,"invalid.csv"),"invalid_input_filename_utc"),"invalid_filename");
        Check(InputClock.FilenameUtc(name,"other")==null,"filename_game_mismatch");
        var offset=Parse(minimal,origin:utc.AddSeconds(-5));
        Check(offset.InputStartOffsetVideoSeconds==5&&offset.Windows[1].RequestedStartVideoSeconds==5,"positive_offset");
        var negative=Parse(minimal,origin:utc.AddSeconds(10));
        Check(negative.Windows[1].AvailableStartVideoSeconds==0&&negative.Windows[1].RequestedStartVideoSeconds==-10,"negative_offset_clip");
        Check(Parse(minimal,duration:2).Windows[0].Expected30HzTicks==60,"short_video");
        var shifted=Parse(minimal,origin:utc.AddMilliseconds(-1));
        Check(shifted.Windows[1].Expected30HzTicks==18000,"input_grid_fractional_origin");
        Check(Has(Read((0,"start"),(1,"stop")),"no_active_snapshots"),"no_snapshots");
        Check(!Parse(minimal+"\ninvalid").Windows.Any(),"invalid_no_mapping");
        Check(Parse("\uFEFF"+minimal).StructurallyValid,"utf8_bom");
        Check(Parse(minimal.Replace("\n","\r\n")).StructurallyValid,"crlf");
        Check(Parse(minimal).Sha256!=Parse(minimal+"\n").Sha256,"whole_file_hash");
        var boundaryRows=Encoding.UTF8.GetBytes(InputClock.ContractHeader+"\n"+Row(0,"start")+"\n"+Row(599999,"sample")+"\n"+Row(600000,"sample")+"\n"+Row(600001,"stop"));
        var boundary=InputClock.Parse(boundaryRows,name,game,utc,700);
        Check(boundary.Windows[0].Samples==1&&boundary.Windows[1].Samples==1,"exclusive_600_second_end");
        bool rejectedUtf8=false;
        try {InputClock.Parse([0xff],name,game,utc,700);} catch(InvalidDataException e){rejectedUtf8=e.Message=="invalid_csv_utf8";}
        Check(rejectedUtf8,"strict_utf8");
        bool rejectedDuration=false;
        try {InputClock.Measure("unread",game,utc,double.NaN);}catch(InvalidDataException e){rejectedDuration=e.Message=="invalid_video_duration";}
        Check(rejectedDuration,"nonfinite_duration_rejected_before_io");
        var serialized=JsonSerializer.Serialize(valid);
        Check(!serialized.Contains("move_x")&&!serialized.Contains("mouse_dx")&&!serialized.Contains(".csv")&&!serialized.Contains("TestUser"),"output_privacy");
        string zero=string.Join(',',Enumerable.Repeat("0",25));
        bool ValidPad(string tail) {
            string v2=InputClock.PadHeader+"\n"+Row(0,"start")+","+zero+"\n"+Row(10,"sample")+","+tail+"\n"+Row(20,"stop")+","+zero;
            return InputClock.Parse(Encoding.UTF8.GetBytes(v2),name,game,utc,700).StructurallyValid;
        }
        Check(ValidPad(zero),"no_controller");
        string suffix=",0,0,0,0,0,0,0,0,0,0,1,0,0,0,0,0,0";
        Check(ValidPad("1,4,32767,-32768,0,0,255,0"+suffix),"xbox_port_and_analog");
        Check(ValidPad("3,1,32767,-32768,0,0,255,0"+suffix),"bluetooth");
        Check(!ValidPad("3,2,32767,-32768,0,0,255,0"+suffix),"sony_invalid_port");
        Check(!ValidPad("2,1,32768,-32768,0,0,255,0"+suffix),"out_of_range_axis");
        Check(!ValidPad("1,4,32767,-32768,0,0,-1,0"+suffix),"negative_trigger");
        Check(!ValidPad("0,0,0,0,0,0,0,0"+suffix),"disconnected_with_state");
        Check(!ValidPad("1,1,0,0,0,0,0,0"+suffix[..^1]+"1"),"xbox_extra");
        return count;
    }
}
