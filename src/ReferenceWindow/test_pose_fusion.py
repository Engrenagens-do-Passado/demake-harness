"""Synthetic camera measurements for the private reference workflow."""

import unittest
import numpy as np
from PoseFusion import fuse, local_steps, short_arc, angular_guide, align_quiet_views
from PoseFusion import guide_translation, retain_angle_holds


class FusionTests(unittest.TestCase):
    def test_sparse_bend_uses_the_reported_position_uncertainty(self):
        frames=np.array([0,15,30,45,75,90,105,120])
        centres=np.array([[0,0],[15,95],[15,245],[95,407],[425,405],[575,383],[700,380],[789,380]])
        weight=np.array([.14,.14,.11,.13,.13,.13,.3,.7])
        marks=np.c_[frames,centres,np.zeros((len(frames),3)),weight]
        def solve(error=None):
            return fuse(0,120,marks,np.empty((0,8)),np.empty((0,11)),np.zeros((121,2)),
                        position_error=error)
        naive=solve()
        self.assertGreater(np.linalg.norm(naive.poses[45,:2]-centres[3]),50.)
        bounded=solve([[30,35],[45,30]])
        self.assertLess(np.linalg.norm(bounded.poses[45,:2]-centres[3]),20.)
        self.assertLess(np.linalg.norm(bounded.poses[30,:2]-centres[2]),15.)
        np.testing.assert_equal(bounded.poses[:,3:],naive.poses[:,3:])
        # New tolerances must not be interpreted as new observations.
        np.testing.assert_equal(solve([[20,120]]).poses,naive.poses)
        for error in ([[0,-1]],[[3.2,5]],[[0,np.nan]],[[0,3,1]],[[30,5],[30,8]]):
            with self.assertRaises(ValueError):
                solve(error)

    def test_resolve_partial_exposure_at_hold_edges(self):
        # A rate of two degrees per frame reaches the hold after 0.6
        # frame, then starts in the other direction 0.4 frame after it.
        frames=np.arange(12)
        angles=np.r_[13.2,11.2,np.full(8,10.),10.9,12.4]
        times=np.arange(111)*.1
        smooth=np.interp(times,frames,angles)
        good=np.full(len(frames),.8)
        output=retain_angle_holds(frames,angles,good,times,smooth,
                                  resolution=.5,resolve_edges=True)
        np.testing.assert_allclose(output[(times>=1.6)&(times<=9.4)],10.)
        np.testing.assert_equal(output[np.arange(12)*10],angles)
        self.assertLessEqual(np.max(abs(output-smooth)),.5+1e-10)
        self.assertTrue(np.all(np.diff(output[:50])<=1e-12))
        self.assertTrue(np.all(np.diff(output[50:])>=-1e-12))
        # A separate scene fit supports the left edge only.
        trusted=np.arange(len(frames))<10
        partial=retain_angle_holds(frames,angles,good,times,smooth,resolve_edges=trusted)
        np.testing.assert_equal(partial[:50],output[:50])
        np.testing.assert_equal(partial[50:],smooth[50:])
        with self.assertRaises(ValueError):
            retain_angle_holds(frames,angles,good,times,smooth,resolve_edges=trusted[1:])
        for sparse in (good*.3, np.r_[0.,good[1:-1],0.]):
            np.testing.assert_allclose(retain_angle_holds(
                frames,angles,sparse,times,smooth,resolve_edges=True),smooth)
        # Do not assume a stop before the last visible change when
        # there is no independent evidence of a faster incoming rate.
        linear=np.r_[12.4,11.2,np.full(8,10.),10.9,11.8]
        straight=np.interp(times,frames,linear)
        np.testing.assert_allclose(retain_angle_holds(
            frames,linear,good,times,straight,resolve_edges=True),straight)

    def test_smoothing_does_not_shorten_an_observed_hold(self):
        source=np.r_[22.,21.,np.full(9,20.),19.5,18.]
        frames=np.arange(100,113)
        times=np.arange(333,375)*.3
        interpolated=np.interp(times,frames,source)
        blurred=np.convolve(np.pad(interpolated,2,mode='edge'),[.1,.2,.4,.2,.1],mode='valid')
        supported=np.full(len(frames),.8)
        result=retain_angle_holds(frames,source,supported,times,blurred)
        inside=(times>=102)&(times<=110)
        self.assertGreater(np.ptp(blurred[inside]),.01)
        np.testing.assert_equal(result[inside],20.)
        np.testing.assert_equal(result[~inside],blurred[~inside])
        for strength,angles in [(supported*0,source),(supported,source+frames*.01)]:
            np.testing.assert_equal(retain_angle_holds(frames,angles,strength,times,blurred),blurred)
        # A large discrepancy may indicate a missing or ambiguous view.
        np.testing.assert_equal(retain_angle_holds(frames,source,supported,times,blurred+5),blurred+5)
        with self.assertRaises(ValueError):
            retain_angle_holds(frames[::-1],source,supported,times,blurred)

    def test_project_motion_with_depth_and_fixed_endpoints(self):
        # Steady camera with a downward tilt, moving forward then left.
        # A wall hides the landmarks in between. Measured motion is
        # in local camera coordinates and has no scale.
        t=np.linspace(0.,1.,17)
        path=np.column_stack([40*t,40*t,np.full(17,64.),np.zeros(17),np.full(17,-30.)])
        original=path.copy()
        support=np.zeros(len(t))
        support[[0,-1]]=1
        guide=np.tile([.9,np.sqrt(.75),0.,-.5],(len(t),1))
        guide[9:]=[.9,0.,-1.,0.]
        updated=guide_translation(path,support,guide)
        np.testing.assert_equal(path,original)
        np.testing.assert_equal(updated[[0,-1]],path[[0,-1]])
        np.testing.assert_equal(updated[:,2:],path[:,2:])
        np.testing.assert_allclose(updated[8,:2],[40.,0.],atol=5.)
        self.assertTrue(np.all(np.diff(updated[:,:2],axis=0)>-.05))
        # Heading changes the interpretation of both forward and strafe.
        path[:,3]=90.
        path[:,:2]=np.c_[-40*t,40*t]
        np.testing.assert_allclose(guide_translation(path,support,guide)[8,:2],[0.,40.],atol=5.)
        support[8]=1
        np.testing.assert_equal(guide_translation(path,support,guide)[8],path[8])

    def test_translation_abstains_without_motion_scale_or_evidence(self):
        path=np.zeros((21,5))
        support=np.zeros(len(path))
        support[[0,-1]]=1
        guide=np.tile([.95,1.,0.,0.],(len(path),1))
        guide[11:,1]=-1.
        np.testing.assert_equal(guide_translation(path,support,guide),path)
        path[:,0]=np.arange(len(path))*6.
        guide[11:]=[.95,0.,-1.,0.]
        for weight in (np.zeros_like(support),np.ones_like(support)):
            np.testing.assert_equal(guide_translation(path,weight,guide),path)
        guide[7:15]=0.
        np.testing.assert_equal(guide_translation(path,support,guide),path)
        guide[:]=[.95,0.,0.,1.]
        np.testing.assert_equal(guide_translation(path,support,guide),path)
        guide[0,1]=np.nan
        with self.assertRaises(ValueError):
            guide_translation(path,support,guide)
        with self.assertRaises(ValueError):
            guide_translation(path,support[:-1],np.zeros_like(guide))

    def test_quiet_view_keeps_measured_rotation_and_is_local(self):
        # The two widely spaced world observations have a small relative
        # yaw bias. The depth track sees the wall stay almost still.
        poses=np.column_stack([np.linspace(178,180,20),np.full(20,-10.)])
        guide=np.tile([.96,.017,-.006],(20,1))
        guide[:3,0]=0
        guide[17:,0]=0
        revised=align_quiet_views(poses,guide)
        np.testing.assert_allclose(np.diff(revised[2:17],axis=0),guide[3:17,1:],atol=1e-10)
        np.testing.assert_equal(revised[[0,1,17,18,19]],poses[[0,1,17,18,19]])
        self.assertAlmostEqual(poses[5,0],178+10/19)
        # Subpixel corrections to an already stable solution only add noise.
        precise=poses*.2
        np.testing.assert_equal(align_quiet_views(precise,guide),precise)
        guide[10,0]=0
        np.testing.assert_equal(align_quiet_views(poses,guide),poses)
        guide[10]=[.96,0.,0.]
        sweep=poses*5
        np.testing.assert_equal(align_quiet_views(sweep,guide),sweep)
        guide[:,1]=.06  # a sustained pan
        np.testing.assert_equal(align_quiet_views(poses,guide),poses)
        guide[0,2]=np.nan
        with self.assertRaises(ValueError):
            align_quiet_views(poses,guide)

    def test_depth_guide_is_local(self):
        motion=np.array([[0.,0.],[1.,2.],[3.,4.],[2.,-.1],[0.,0.]])
        evidence=np.array([[0.,0.,0.],[.89,.6,2.2],[.11,0.,0.],[.9,-7.,-.9],[0.,0.,0.]])
        rates=angular_guide(motion,evidence)
        np.testing.assert_allclose(rates[[0,2,3,4]],motion[[0,2,3,4]])
        self.assertTrue(.6<rates[1,0]<1 and 2<rates[1,1]<2.2)
        self.assertEqual(motion[1,0],1)
        with self.assertRaises(ValueError):
            angular_guide(motion,evidence[1:])
        evidence[2,2]=np.nan
        with self.assertRaises(ValueError):
            angular_guide(motion,evidence)

    def test_bundle_displacement_not_position(self):
        rates=np.array([[0.,0.],[1.,2.],[3.,4.],[2.,-.1],[0.,0.]])
        no_depth=np.zeros((5,3))
        turns=[[0,2,4.8,5.8,.8],[2,4,-40.,0.,.9]]
        revised=angular_guide(rates,no_depth,turns)
        self.assertTrue(4<revised[:3,0].sum()<4.8)
        self.assertTrue(5.8<revised[:3,1].sum()<6)
        np.testing.assert_allclose(revised[2]-revised[1],rates[2]-rates[1])
        np.testing.assert_allclose(revised[[0,3,4]],rates[[0,3,4]])
        for bounds in [[1,5],[2,2],[1.5,3],[-1,0]]:
            with self.assertRaises(ValueError):
                angular_guide(rates,no_depth,[[*bounds,0,0,.8]])
        with self.assertRaises(ValueError):
            angular_guide(rates,no_depth,[turns[0],turns[0]])

    def setUp(self):
        self.start = 10
        self.end = 40
        self.anchors = np.array(
            [[10, 0, 3, 1, 179, 1, 1], [40, 30, 3, 1, -178, 1, 1]], dtype=float
        )
        self.gyro = np.zeros((self.end+1, 2))
        self.gyro[:, 0] = 0.1

    def solve(self, angles=None):
        return fuse(
            self.start, self.end, self.anchors, np.empty((0, 8)),
            np.empty((0, 11)), self.gyro, orientation=angles
        )

    def test_short_arc_and_separate_pitch(self):
        baseline = self.solve()
        pose = self.solve([[25, -172, -24, 0, 0.9]])
        np.testing.assert_allclose(pose.poses[:, :4], baseline.poses[:, :4])
        # An extra angle can change the residual at a measured endpoint.
        # It must not turn any empty position into a supported one.
        np.testing.assert_array_equal(pose.support > 0, baseline.support > 0)
        np.testing.assert_array_equal(pose.coverage, baseline.coverage)
        self.assertLess(abs(pose.poses[15, 4] + 24), 1)
        self.assertLess(np.max(np.abs(np.diff(pose.poses[:, 3]))), 1)
        self.assertLess(abs(short_arc(pose.poses[-1, 3] + 178)), .05)

    def test_independent_bearing_cannot_create_position_support(self):
        pose = self.solve([[25, -165, 30, 0.9, 0]])
        self.assertLess(abs(short_arc(pose.poses[15, 3] + 165)), 1)
        np.testing.assert_allclose(pose.poses[:, 4], 1, atol=1e-4)
        self.assertEqual(pose.support[15], 0)
        self.assertTrue(np.isnan(pose.residual[15]))

    def test_ignore_outside_interval(self):
        original = self.solve()
        other = self.solve([[4, 45, 0, 1, 1], [41, 179, 30, 1, 1]])
        np.testing.assert_array_equal(original.poses, other.poses)

    def test_invalid_independent_measurements(self):
        for row in ([12, 30, 1, 1], [12.2, 2, 3, 0, 1], [12, 0, 95, 1, 1],
                    [12, np.inf, 1, 1, 1], [12, 50, 30, -1, 0], [12, 50, 30, 1, 1.1]):
            with self.subTest(row=row), self.assertRaises(ValueError):
                self.solve([row])

    def test_rejected_trace_is_not_a_jump(self):
        starts = np.array([[10, 20, 0, 0, 0, 0, 0, 1]], dtype=float)
        path = np.array([[0, 11, 1, 0, 0, 0, 0, 0, 0, 0, 0],
                         [0, 14, 60, 0, 0, 90, 0, 0, 0, 0, 0],
                         [0, 15, 61, 0, 0, 90, 0, 0, 0, 0, 0]], dtype=float)
        delta, weights = local_steps(10, 15, starts, path)
        np.testing.assert_equal(weights[1], [1, 0, 0, 0, 1])
        np.testing.assert_equal(delta[1, :, 0], [1, 0, 0, 0, 1])
        self.assertEqual(np.abs(delta[:, :, 3]).max(), 0)


if __name__ == "__main__":
    unittest.main()
